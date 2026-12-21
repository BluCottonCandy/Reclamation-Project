namespace Content.Shared._ReclamationProject.TriesteCompany;

public static class TriesteJobs
{
    public static bool Contains(string? jobId) =>
        jobId?.StartsWith("TriesteCompany", StringComparison.Ordinal) == true;
}
