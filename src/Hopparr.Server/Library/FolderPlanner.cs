using System.Text.RegularExpressions;
using Hopparr.Server.Releases;

namespace Hopparr.Server.Library;

/// <summary>Finds out what is wrong with the folders of a movie or series. It changes nothing.</summary>
/// <param name="downloads">The folder of all downloads, whose names tell the quality of a movie.</param>
public sealed partial class FolderPlanner(LibraryFolder library, string downloads)
{
    /// <param name="name">Of the right folder.</param>
    /// <param name="videos">Everything that Jellyfin has of the movie.</param>
    /// <param name="others">The videos of all other movies.</param>
    public FolderPlan PlanMovie(string name, IReadOnlyList<KnownVideo> videos, IReadOnlyCollection<string> others)
    {
        var present = videos
            .Select(v => (Video: v, Kind: library.KindOf(v.Path)))
            .Where(v => v.Kind is not (LibraryFileKind.OutsideLibrary or LibraryFileKind.Missing))
            .Select(v => (v.Video.Path, Folder: v.Kind == LibraryFileKind.Folder ? v.Video.Path : Path.GetDirectoryName(v.Video.Path)!))
            .ToList();
        var resolutions = videos.ToLookup(v => v.Path, v => v.Resolution);

        return Plan(name, present, others, (from, files, folder, names) =>
        {
            // In a folder below, only what Jellyfin takes for the movie is one. The rest is a bonus.
            var movies = files
                .Where(f => resolutions.Contains(f) || (Path.GetDirectoryName(f) == from && TorrentContent.IsVideo(f) && !TorrentContent.IsExtra(Path.GetFileName(f))))
                .Select(f => Path.ChangeExtension(f, null))
                .ToList();
            var renamed = new Dictionary<string, string>();
            foreach (var file in files.Where(f => movies.Contains(Path.ChangeExtension(f, null)) && (TorrentContent.IsVideo(f) || resolutions.Contains(f))))
            {
                var stem = Path.ChangeExtension(file, null);
                renamed[stem] = from == folder && Path.GetDirectoryName(file) == folder && IsVersionOf(name, Path.GetFileName(stem))
                    ? stem
                    : names.FreeStem(stem, Path.Combine(folder, name), SuffixOf(file, movies, name, Path.GetFileName(from), resolutions[file].FirstOrDefault()));
            }
            foreach (var file in files)
            {
                // Subtitles, pictures and texts are named after their video. "film.extended.srt" belongs to "film.extended.mkv" if there is one.
                var owner = renamed.Keys.Where(stem => file.StartsWith(stem, StringComparison.Ordinal) && file[stem.Length..] is ['.' or '-', ..]).MaxBy(stem => stem.Length);
                names.Move(file, owner is null ? Path.Combine(folder, Path.GetRelativePath(from, file)) : renamed[owner] + file[owner.Length..]);
            }
        });
    }

    /// <inheritdoc cref="PlanMovie"/>
    /// <param name="folders">Where Jellyfin has the series.</param>
    /// <param name="others">The folders of all other series.</param>
    public FolderPlan PlanSeries(string name, IReadOnlyList<string> folders, IReadOnlyCollection<string> others)
    {
        var seasons = new Dictionary<int, string>();
        var present = folders.Where(f => (library.Contains(f) || f == library.Root) && Directory.Exists(f)).Select(f => (f, f)).ToList();
        return Plan(name, present, others, (from, files, folder, names) =>
        {
            foreach (var season in Directory.EnumerateDirectories(from).Where(f => LibraryFolder.TargetOf(f) is null).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal))
                if (EpisodeName.Parse(season).Season is { } number) seasons.TryAdd(number, season);
            foreach (var file in files)
            {
                var parts = Path.GetRelativePath(from, file).Split('/');
                // "Season 1" and "Season 01" become one folder. Nothing in the right one moves.
                if (from != folder && parts.Length > 1 && EpisodeName.Parse(parts[0]).Season is { } number) parts[0] = seasons[number];
                names.Move(file, Path.Combine([folder, .. parts]));
            }
        });
    }

    /// <param name="items">What Jellyfin has, with the folder of each.</param>
    /// <param name="nameFiles">Gives every file in one of the folders its new path.</param>
    private FolderPlan Plan(
        string name, IReadOnlyList<(string Path, string Folder)> items, IReadOnlyCollection<string> others,
        Action<string, IReadOnlyList<string>, string, NewPaths> nameFiles)
    {
        List<string> usable = [];
        List<BlockedFolder> blocked = [];
        foreach (var (path, folder) in items.DistinctBy(i => i.Folder == library.Root ? i.Path : i.Folder))
        {
            if (library.ObstacleOf(folder, others) is { } reason) blocked.Add(new BlockedFolder(reason == FolderObstacle.NoOwnFolder ? path : folder, reason));
            else usable.Add(folder);
        }

        var standard = Path.Combine(library.Root, name);
        var right = Directory.Exists(standard) ? standard
            : usable.Find(f => Path.GetFileName(f) == name)
            ?? (usable.Count > 0 ? Path.Combine(Path.GetDirectoryName(usable[0])!, name) : standard);
        var wrong = usable.Where(f => f != right).ToList();
        blocked.RemoveAll(b => b.Path == right);
        if (Directory.Exists(right) && library.ObstacleOf(right, others) is { } inTheWay)
            return new FolderPlan(right, [], new Dictionary<string, string>(), [.. blocked, .. wrong.Select(f => new BlockedFolder(f, inTheWay))]) { Obstacle = inTheWay };

        // What is in the first folder stays in its place there, unless it gets another name. If the right one does not exist, it is the first wrong one.
        var folders = Directory.Exists(right) ? wrong.Prepend(right).ToList() : wrong;
        var names = new NewPaths(folders.FirstOrDefault(), right);
        var files = folders.SelectMany(library.AllIn).Distinct().Order(StringComparer.Ordinal)
            // One of the folders can be in another one.
            .GroupBy(file => folders.Where(f => file.StartsWith(f + "/", StringComparison.Ordinal)).MaxBy(f => f.Length)!)
            .ToDictionary(g => g.Key, g => g.ToList());
        names.Occupy(files.Values.SelectMany(f => f), folders.SelectMany(LibraryFolder.FoldersIn));
        foreach (var folder in folders.Where(files.ContainsKey)) nameFiles(folder, files[folder], right, names);
        return new FolderPlan(right, wrong, names.Moves, blocked);
    }

    /// <summary>What comes after the folder's name in the name of a video, such as " - BluRay-1080p".</summary>
    /// <param name="stems">Of all videos in the folder.</param>
    private string SuffixOf(string video, List<string> stems, string name, string oldFolder, int? resolution)
    {
        var stem = Path.GetFileNameWithoutExtension(video);
        if (Part().Match(stem) is { Success: true } part
            && stems.Count(s => Part().Match(Path.GetFileName(s)) is { Success: true } other && other.Groups[1].Value == part.Groups[1].Value) > 1)
        {
            // Jellyfin plays the parts of a movie one after the other.
            return $"-{part.Groups[2].Value}";
        }
        // A version that has a name keeps it, such as "Director's Cut".
        if (new[] { name, oldFolder }.FirstOrDefault(n => WithYear().IsMatch(n) && stem.StartsWith(n + " - ", StringComparison.OrdinalIgnoreCase)) is { } known)
            return stem[known.Length..];
        return LabelSuffix(QualityResolver.LabelOf(new DownloadName(LibraryFolder.TargetOf(video) ?? video, downloads).Release, resolution));
    }

    public static string LabelSuffix(string? label) => label is null ? "" : $" - {label}";

    /// <summary>Whether Jellyfin shows a video with this name as a version of the movie: it starts like its folder.</summary>
    private static bool IsVersionOf(string folderName, string video) =>
        video.StartsWith(folderName, StringComparison.OrdinalIgnoreCase) && video[folderName.Length..].TrimStart() is "" or ['-' or '_' or '.' or '[', ..];

    [GeneratedRegex(@"^(.*?)[ ._-]*((?:cd|dvd|part|pt|disc|disk)[ ._-]*(?:\d+|[a-d]))$", RegexOptions.IgnoreCase)]
    private static partial Regex Part();

    [GeneratedRegex(@"\(\d{4}\)")]
    private static partial Regex WithYear();

    /// <summary>Where the files go. None gets a path that another one has or gets, so nothing is overwritten in any order.</summary>
    /// <param name="first">The folder that takes in the others.</param>
    /// <param name="right">What it is called afterwards.</param>
    private sealed class NewPaths(string? first, string right)
    {
        private readonly Dictionary<string, string> moves = [];
        private readonly HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Those of <see cref="taken"/> that are a file or a link, without the names that only belong to a video. No folder can be there.</summary>
        private readonly HashSet<string> files = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, string> Moves => moves;

        public void Occupy(IEnumerable<string> presentFiles, IEnumerable<string> presentFolders)
        {
            foreach (var place in presentFiles.Select(PlaceOf).OfType<string>()) Take(place);
            folders.UnionWith(presentFolders.Select(PlaceOf).OfType<string>());
        }

        /// <summary>A name for a video without its extension, so that its subtitles can share it.</summary>
        /// <param name="current">What it has now.</param>
        public string FreeStem(string current, string start, string suffix)
        {
            var stem = start + suffix;
            for (var n = 2; !IsPlaceOf(current, stem) && taken.Contains(stem); n++)
                stem = suffix == "" ? $"{start} - {n}" : $"{start}{suffix} {n}";
            taken.Add(stem);
            return stem;
        }

        public void Move(string file, string to)
        {
            if (!IsPlaceOf(file, to)) to = Path.Combine(FreeFolder(Path.GetDirectoryName(to)!), Path.GetFileName(to));
            var free = to;
            for (var n = 2; !IsPlaceOf(file, free) && (taken.Contains(free) || folders.Contains(free)); n++)
                free = $"{Path.ChangeExtension(to, null)} - {n}{Path.GetExtension(to)}";
            Take(free);
            if (free != file) moves[file] = free;
        }

        /// <summary>The folder itself, or another one when a link has its name: what is put into that would land in a download.</summary>
        private string FreeFolder(string folder)
        {
            if (folder == right) return folder;
            var start = Path.Combine(FreeFolder(Path.GetDirectoryName(folder)!), Path.GetFileName(folder));
            var free = start;
            // Not " - 2", because "Season 01 - 2" looks like two seasons.
            for (var n = 2; files.Contains(free); n++) free = $"{start} ({n})";
            folders.Add(free);
            return free;
        }

        /// <summary>Where a file of the first folder is when only that has been renamed. Null for the others, which leave their folder.</summary>
        private string? PlaceOf(string path) =>
            first is not null && path.StartsWith(first + "/", StringComparison.Ordinal) ? right + path[first.Length..] : null;

        private bool IsPlaceOf(string path, string to) => string.Equals(PlaceOf(path), to, StringComparison.OrdinalIgnoreCase);

        private void Take(string path)
        {
            files.Add(path);
            taken.Add(path);
            if (TorrentContent.IsVideo(path)) taken.Add(Path.ChangeExtension(path, null));
        }
    }
}
