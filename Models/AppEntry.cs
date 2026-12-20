using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace AppSpot.Models;

public enum LaunchKind
{
    Executable,
    Shortcut,
    AppsFolderAumid
}

public readonly record struct SearchTermKey(
    string Text,
    string Compact,
    string PinyinFull,
    string PinyinInitials,
    string WordInitials);

public sealed class AppEntry : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private string _matchBadge = string.Empty;
    private int _score;
    private bool _isPinned;
    private int _launchCount;

    public string Id { get; init; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string LaunchTarget { get; set; } = string.Empty;
    public LaunchKind LaunchKind { get; set; }
    public string WorkingDirectory { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string IconSourcePath { get; set; } = string.Empty;
    public string SourceTag { get; set; } = string.Empty;

    public HashSet<string> Aliases { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string ExeStem { get; set; } = string.Empty;

    // Precomputed search keys
    public string NameLower { get; set; } = string.Empty;
    public string NameCompact { get; set; } = string.Empty;
    public string PinyinFull { get; set; } = string.Empty;
    public string PinyinInitials { get; set; } = string.Empty;
    public string WordInitials { get; set; } = string.Empty;
    public List<SearchTermKey> SearchTerms { get; } = [];

    public DateTime? LastLaunchedUtc { get; set; }
    public bool IsHidden { get; set; }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned != value)
            {
                _isPinned = value;
                OnPropertyChanged();
            }
        }
    }

    public int LaunchCount
    {
        get => _launchCount;
        set
        {
            if (_launchCount != value)
            {
                _launchCount = value;
                OnPropertyChanged();
            }
        }
    }

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (!ReferenceEquals(_icon, value))
            {
                _icon = value;
                OnPropertyChanged();
            }
        }
    }

    public string MatchBadge
    {
        get => _matchBadge;
        set
        {
            if (_matchBadge != value)
            {
                _matchBadge = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasMatchBadge));
            }
        }
    }

    public bool HasMatchBadge => !string.IsNullOrEmpty(_matchBadge);

    public int Score
    {
        get => _score;
        set
        {
            if (_score != value)
            {
                _score = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
