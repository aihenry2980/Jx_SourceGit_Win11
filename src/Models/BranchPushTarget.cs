using System;
using System.Collections.Generic;

namespace SourceGit.Models
{
    public sealed record BranchPushTarget(Remote Remote, string Branch, bool SetTracking)
    {
        public static Remote FindRemote(List<Remote> remotes, string value)
        {
            return remotes.Find(r => r.Name == value) ??
                remotes.Find(r => (r.PushURL ?? r.URL) == value);
        }

        public static BranchPushTarget Resolve(Dictionary<string, string> config, List<Remote> remotes,
            string local, string upstream, string defaultRemote, bool interactive = false)
        {
            if (string.IsNullOrEmpty(local))
                return null;

            var prefix = $"branch.{local}.";
            config.TryGetValue(prefix + "pushremote", out var preferred);
            config.TryGetValue(prefix + "merge", out var merge);
            config.TryGetValue(prefix + "remote", out var trackingRemote);
            var hasTracking = !string.IsNullOrEmpty(upstream) || !string.IsNullOrEmpty(merge);
            if (!string.IsNullOrEmpty(preferred))
            {
                // The interactive dialog can also push to a URL. Unattended actions
                // must never fall back to the pull remote if this target is missing.
                var remote = FindRemote(remotes, preferred);
                if (remote == null && interactive)
                    remote = new Remote { Name = preferred };
                if (remote == null)
                    return null;

                var name = string.IsNullOrEmpty(merge) ? local : merge;
                if (name.StartsWith("refs/heads/", StringComparison.Ordinal))
                    name = name.Substring("refs/heads/".Length);
                return new(remote, name, !hasTracking);
            }

            if (!string.IsNullOrEmpty(upstream))
            {
                const string refs = "refs/remotes/";
                if (upstream.StartsWith(refs, StringComparison.Ordinal))
                    upstream = upstream.Substring(refs.Length);
                var tracking = remotes.Find(r => r.Name == trackingRemote && upstream.StartsWith(r.Name + "/", StringComparison.Ordinal))
                    ?? remotes.Find(r => upstream.StartsWith(r.Name + "/", StringComparison.Ordinal));
                if (tracking != null)
                    return new(tracking, upstream.Substring(tracking.Name.Length + 1), false);
            }

            var fallback = remotes.Find(r => r.Name == defaultRemote);
            if (fallback == null && remotes.Count > 0 && (interactive || remotes.Count == 1))
                fallback = remotes[0];
            return fallback == null ? null : new(fallback, local, !hasTracking);
        }
    }
}
