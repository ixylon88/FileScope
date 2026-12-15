namespace FileScope.Contracts;

public interface IExternalLinkService
{
    bool TryOpen(Uri uri);
}
