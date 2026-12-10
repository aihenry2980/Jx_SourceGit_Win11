using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class QueryMatchingBranches : Command
    {
        public QueryMatchingBranches(string repo, string query)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = "for-each-ref --format=\"%(refname)\" refs/heads refs/remotes";
            _query = query;
        }

        public async Task<List<string>> GetResultAsync()
        {
            var result = await ReadToEndAsync().ConfigureAwait(false);
            CancellationToken.ThrowIfCancellationRequested();
            if (!result.IsSuccess)
                throw new InvalidOperationException(result.StdErr);

            var matches = new List<string>();
            foreach (var reference in result.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                CancellationToken.ThrowIfCancellationRequested();
                string name;
                if (reference.StartsWith("refs/heads/", StringComparison.Ordinal))
                    name = reference[11..];
                else if (reference.StartsWith("refs/remotes/", StringComparison.Ordinal) && !reference.EndsWith("/HEAD", StringComparison.Ordinal))
                    name = reference[13..];
                else
                    continue;
                if (Models.BranchNameMatcher.Rank(name, _query) >= 0)
                    matches.Add(name);
            }
            return matches;
        }

        private readonly string _query;
    }
}
