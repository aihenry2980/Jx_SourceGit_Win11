using System;
using System.Threading;

namespace SourceGit.ViewModels
{
    public partial class Repository
    {
        public bool IsRepositoryFetchRunning => _activeFetchOperations > 0 || IsQuickFetching || IsAutoFetching;
        public bool IsFetching => IsRepositoryFetchRunning || IsBackgroundRecursiveFetchRunning;

        internal IDisposable TrackFetchActivity()
        {
            _activeFetchOperations++;
            NotifyFetchActivityChanged();
            return new FetchActivityScope(this);
        }

        private void NotifyFetchActivityChanged()
        {
            OnPropertyChanged(nameof(IsRepositoryFetchRunning));
            OnPropertyChanged(nameof(IsFetching));
        }

        private sealed class FetchActivityScope(Repository repository) : IDisposable
        {
            public void Dispose()
            {
                var owner = Interlocked.Exchange(ref _repository, null);
                if (owner == null)
                    return;
                owner._activeFetchOperations--;
                owner.NotifyFetchActivityChanged();
            }

            private Repository _repository = repository;
        }

        private int _activeFetchOperations;
    }
}
