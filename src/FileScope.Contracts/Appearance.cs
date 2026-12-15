namespace FileScope.Contracts;

public enum AppTheme { Light, Dark }

public enum StatusTone { Neutral, Success, Information, Warning, Error }

public sealed record WindowPreferences(double Width, double Height, bool Maximized);
