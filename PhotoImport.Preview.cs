// Arbeit im Hintergrund: ein Thread mit offener Verbindung zum Gerät, Vorschaubilder und große Ansicht.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Media;

namespace PhotoImport
{
    // Dauerhafter Thread für alle Zugriffe auf das Gerät. Aufträge laufen nacheinander.
    class Worker
    {
        public class Job
        {
            internal Action Action;
            internal readonly ManualResetEvent Finished = new ManualResetEvent(false);
            volatile bool done;
            public Exception Error { get; internal set; }       // erst gültig, wenn Done
            public bool Done { get { return done; } internal set { done = value; } }
            public bool Wait(int milliseconds) { return Finished.WaitOne(milliseconds); }
        }

        readonly BlockingCollection<Job> jobs = new BlockingCollection<Job>();

        // Beendet den Thread nach den schon erteilten Aufträgen.
        public void Stop() { jobs.CompleteAdding(); }

        public Worker(string name)
        {
            Thread thread = new Thread(Loop) { IsBackground = true, Name = name };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public Job Run(Action action)
        {
            Job job = new Job { Action = action };
            jobs.Add(job);
            return job;
        }

        void Loop()
        {
            foreach (Job job in jobs.GetConsumingEnumerable())
            {
                try { job.Action(); }
                catch (Exception error) { job.Error = error; }
                job.Done = true;
                job.Finished.Set();
            }
        }
    }

    // Eine Datei für die große Ansicht. Picture ist null, wenn Windows das Format nicht kennt.
    class ViewResult { public int Id, Rotation; public string Path, Error; public ImageSource Picture; }

    class ViewProgress : CopyProgress { public volatile int Id; public long Size; }

    // Zustand eines Arbeitsschritts samt Wünschen des Fensters (Wanted ...) und fertigen Bildern.
    class StepState : ImportState
    {
        public volatile List<MediaEntry> Items;
        public ConcurrentStack<int> Wanted, ViewWanted, ViewHovered;
        public readonly ViewProgress ViewProgress = new ViewProgress();
        public readonly ConcurrentQueue<Thumbnail> Thumbnails = new ConcurrentQueue<Thumbnail>();
        public readonly ConcurrentQueue<ViewResult> Viewed = new ConcurrentQueue<ViewResult>();
    }

    // Gefundene Dateien und die Verbindung zum Gerät. Alle Methoden laufen im Worker-Thread.
    class PreviewSession
    {
        readonly string viewFolder;
        List<MediaEntry> entries = new List<MediaEntry>();
        readonly Dictionary<int, int> place = new Dictionary<int, int>();       // Id -> Stelle in entries

        public PreviewSession(string viewFolder) { this.viewFolder = viewFolder; }

        MediaEntry Entry(int id) { return entries[place[id]]; }

        public void Release()
        {
            List<MediaEntry> old = entries;
            entries = new List<MediaEntry>();
            place.Clear();
            if (old.Count > 0) old[0].Source.Dispose();
        }

        public void Scan(Search search, StepState state)
        {
            Release();
            entries = Importer.Find(search, true, state);
            for (int i = 0; i < entries.Count; i++) place[entries[i].Id] = i;
            state.Items = entries;
        }

        public void ImportSelected(int[] ids, string targetFolder, bool monthFolders, StepState state)
        {
            Importer.Import(Array.ConvertAll(ids, Entry), targetFolder, DateTime.MinValue, null, monthFolders, state);
        }

        public void ImportAll(Search search, bool monthFolders, StepState state)
        {
            Release();
            Importer.Run(search, monthFolders, state);
        }

        // Läuft, solange die Vorschau offen ist: große Ansicht, ihre Nachbarn, sichtbare Bilder, deren Drehung, dann der Rest.
        public void LoadPictures(StepState state)
        {
            Dictionary<int, Thumbnail> loaded = new Dictionary<int, Thumbnail>();       // null = hat kein Vorschaubild
            Stack<Thumbnail> turn = new Stack<Thumbnail>();
            Dictionary<int, ViewResult> views = new Dictionary<int, ViewResult>();      // fertig aufbereitete Fotos: das gezeigte und seine Nachbarn
            Queue<int> ahead = new Queue<int>();
            CopyProgress quiet = new CopyProgress();
            int position = 0, id;
            while (!state.Cancel)
            {
                if (state.ViewWanted.TryPop(out id) && place.ContainsKey(id))
                {
                    state.ViewWanted.Clear();       // nur der letzte Wunsch zählt
                    ViewResult view;
                    if (!views.TryGetValue(id, out view) || !File.Exists(view.Path))
                    {
                        state.ViewProgress.BytesDone = 0;
                        state.ViewProgress.Size = Entry(id).Size;
                        state.ViewProgress.Id = id;
                        view = LoadView(id, state.ViewProgress);
                    }
                    state.Viewed.Enqueue(view);
                    // Nachbarn vorbereiten, damit das Blättern sofort geht. Nur Fotos, Videos sind zu groß dafür.
                    Dictionary<int, ViewResult> keep = new Dictionary<int, ViewResult>();
                    if (view.Picture != null) keep[id] = view;
                    ahead.Clear();
                    foreach (int step in new[] { 1, -1, 2 })
                    {
                        int at = place[id] + step;
                        if (at < 0 || at >= entries.Count || entries[at].Kind != "Foto") continue;
                        ViewResult near;
                        if (views.TryGetValue(entries[at].Id, out near)) keep[near.Id] = near; else ahead.Enqueue(entries[at].Id);
                    }
                    views = keep;
                    continue;
                }
                bool hovered = state.ViewHovered.TryPop(out id) && place.ContainsKey(id);
                if (hovered || ahead.Count > 0)
                {
                    if (!hovered) id = ahead.Dequeue();
                    if (views.ContainsKey(id)) continue;
                    if (views.Count >= 6) views.Clear();        // je Bild etwa 20 MB
                    ViewResult view = LoadView(id, quiet);
                    if (view.Picture != null) views[id] = view;
                    continue;
                }
                bool visible = state.Wanted.TryPop(out id) && place.ContainsKey(id);
                if (!visible)
                {
                    if (turn.Count > 0)
                    {
                        // Die Drehung steht in der Datei. Sie bleibt für die große Ansicht liegen, die dann nicht mehr warten muss.
                        Thumbnail turned = turn.Pop();
                        turned.Rotation = PreviewFiles.GetRotation(Entry(turned.Id), viewFolder);
                        if (turned.Rotation != 0) state.Thumbnails.Enqueue(turned);
                        continue;
                    }
                    while (position < entries.Count && loaded.ContainsKey(entries[position].Id)) position++;
                    if (position >= entries.Count) { Thread.Sleep(30); continue; }
                    id = entries[position].Id;
                }
                Thumbnail picture;
                if (!loaded.TryGetValue(id, out picture))
                {
                    picture = loaded[id] = PreviewFiles.GetThumbnail(Entry(id));
                    if (picture != null) state.Thumbnails.Enqueue(picture);
                }
                if (visible && picture != null) turn.Push(picture);
            }
        }

        ViewResult LoadView(int id, CopyProgress progress)
        {
            MediaEntry entry = Entry(id);
            ViewResult view = new ViewResult { Id = id };
            try
            {
                view.Path = PreviewFiles.GetFile(entry, viewFolder, progress);
                if (entry.Kind != "Foto") view.Rotation = LocalFile.GetVideoRotation(view.Path);
                else
                {
                    // HEIC dreht Windows beim Laden selbst.
                    string extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                    int degrees = extension == ".heic" || extension == ".heif" ? 0 : LocalFile.GetPhotoRotation(view.Path);
                    try { view.Picture = Pictures.Load(view.Path, degrees); } catch (Exception) { }
                }
            }
            catch (Exception error) { view.Error = error.GetBaseException().Message; }
            return view;
        }
    }
}
