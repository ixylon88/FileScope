namespace FileScope.Contracts;

public enum AppTheme { Light, Dark }

public enum FileMenuSpacing { Standard, Large, ExtraLarge }

public enum StatusTone { Neutral, Success, Information, Warning, Error }

public sealed record WindowPreferences(double Width, double Height, bool Maximized);
