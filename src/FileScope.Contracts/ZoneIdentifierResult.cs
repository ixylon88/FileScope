namespace FileScope.Contracts;

public enum ZoneReadStatus { Missing, Read, Unreadable, TooLarge }

public sealed record ZoneField(string Section, string Key, string Value);

public sealed record ZoneIdentifierResult(ZoneReadStatus Status, IReadOnlyList<ZoneField> Fields);
