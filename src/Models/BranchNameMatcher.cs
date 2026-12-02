using System;

namespace SourceGit.Models
{
    public static class BranchNameMatcher
    {
        // Prefer literal matches, then allow abbreviated names such as dvlp -> develop.
        public static int Rank(string name, string query)
        {
            if (string.IsNullOrEmpty(query))
                return 0;
            if (string.IsNullOrEmpty(name))
                return -1;
            if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                return 0;
            if (name.Contains(query, StringComparison.OrdinalIgnoreCase))
                return 1;

            var matched = 0;
            foreach (var character in name)
            {
                if (char.ToUpperInvariant(character) == char.ToUpperInvariant(query[matched]) && ++matched == query.Length)
                    return 2;
            }
            return -1;
        }
    }
}
