using log4net;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Threading;
using TroveTools.NET.Converter;
using TroveTools.NET.DataAccess;
using TroveTools.NET.Framework;
using TroveTools.NET.Model;
using TroveTools.NET.Properties;

namespace TroveTools.NET.ViewModel
{
    class TrovesaurusViewModel : ViewModelBase
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static object _lockNewsItems = new object(), _lockCalendarItems = new object(), _lockOnlineStreams = new object();

        private DelegateCommand<string> _LaunchTrovesaurusCommand, _LaunchTrovesaurusLivestreamsCommand, _LaunchTroveNewsCommand,
            _LaunchNewsItemCommand, _LaunchNewsCategoryCommand, _LaunchTrovesaurusCalendarCommand;
        private DelegateCommand _RefreshDataCommand;
        private CollectionViewSource _NewsView = new CollectionViewSource(), _CalendarView = new CollectionViewSource(), _StreamsView = new CollectionViewSource();
        private DispatcherTimer _StatusTimer = null;
        private DateTime lastUpdateCheck = DateTime.MinValue;

        public TrovesaurusViewModel()
        {
            // Enable Collection Synchronization on all ObservableCollection objects
            BindingOperations.EnableCollectionSynchronization(NewsItems, _lockNewsItems);
            BindingOperations.EnableCollectionSynchronization(CalendarItems, _lockCalendarItems);
            BindingOperations.EnableCollectionSynchronization(OnlineStreams, _lockOnlineStreams);

            DisplayName = Strings.TrovesaurusViewModel_DisplayName;

            _NewsView.Source = NewsItems;
            _CalendarView.Source = CalendarItems;
            _StreamsView.Source = OnlineStreams;

            // Shop promotions are filtered out of the news list rather than skipped while loading, so that toggling
            // them back on is instant instead of refetching the feed
            _NewsView.View.Filter = item => ShowNewsShopOffers || !((TroveNewsItem)item).IsShopOffer;
        }

        public void LoadData(object param = null)
        {
            // Load Trove news and Trovesaurus calendar and streams data from their APIs
            try
            {
                log.Info("Loading Trove news, and Trovesaurus calendar and streams data");
                if (_StatusTimer == null) StartStatusTimer();
                CheckStatus();

                TroveNewsFeed.RefreshNewsList();
                lock (_lockNewsItems)
                {
                    NewsItems.Clear();
                    foreach (var item in TroveNewsFeed.NewsList) NewsItems.Add(item);
                }

                TrovesaurusApi.RefreshCalendarList();
                CalendarItems.Clear();
                foreach (var item in TrovesaurusApi.CalendarList) CalendarItems.Add(item);

                TrovesaurusApi.RefreshStreamList();
                OnlineStreams.Clear();
                foreach (var item in TrovesaurusApi.StreamList) OnlineStreams.Add(item);

                CalendarView.SortDescriptions.Clear();
                CalendarView.SortDescriptions.Add(new SortDescription("EndDateTime", ListSortDirection.Ascending));

                log.Info("Trove news, and Trovesaurus calendar and streams data loaded successfully");
            }
            catch (Exception ex)
            {
                log.Error("Error loading Trove news, or Trovesaurus calendar or streams", ex);
            }
        }

        public void Closing()
        {
            StopStatusTimer();
        }

        public void StartStatusTimer()
        {
            try
            {
                log.InfoFormat("Starting application update timer");
                if (_StatusTimer == null)
                {
                    _StatusTimer = new DispatcherTimer();
                    _StatusTimer.Tick += (s, e) => CheckStatus();
                }
                _StatusTimer.Interval = new TimeSpan(0, 1, 0);
                _StatusTimer.Start();
            }
            catch (Exception ex)
            {
                log.Error("Error starting application update timer", ex);
            }
        }

        public void StopStatusTimer()
        {
            _StatusTimer?.Stop();
        }

        private void CheckStatus()
        {
            try
            {
                CheckForUpdates();
            }
            catch (Exception ex) { log.Error("Trovesaurus check status error", ex); }
        }

        public void CheckForUpdates(bool update = false)
        {
            try
            {
                if (update || lastUpdateCheck < DateTime.Now.AddMinutes(-29.5))
                {
                    var updateAvailable = ApplicationDetails.UpdateAvailable();
                    lastUpdateCheck = DateTime.Now;

                    if (update)
                    {
                        if (updateAvailable)
                            UpdateApplication();
                        else
                            log.Info("No new application updates available");
                    }
                    else if (updateAvailable)
                    {
                        Action updateApp = UpdateApplication;
                        MainWindowViewModel.Instance.ViewCommandManager.InvokeLoaded("ShowTrayTip", "New application update available: please quit and restart the application to receive the update", updateApp);
                    }
                }
            }
            catch (Exception ex) { log.Error("Error checking for updates", ex); }
        }

        public void UpdateApplication()
        {
            try
            {
                log.Info("Updating application to latest version");
                ApplicationDetails.UpdateApplication();
            }
            catch (Exception ex) { log.Error("Error updating application", ex); }
        }

        public ObservableCollection<TroveNewsItem> NewsItems { get; } = new ObservableCollection<TroveNewsItem>();

        public ObservableCollection<TrovesaurusCalendarItem> CalendarItems { get; } = new ObservableCollection<TrovesaurusCalendarItem>();

        public ObservableCollection<TrovesaurusOnlineStream> OnlineStreams { get; } = new ObservableCollection<TrovesaurusOnlineStream>();

        public ICollectionView NewsView
        {
            get { return _NewsView.View; }
        }

        public ICollectionView CalendarView
        {
            get { return _CalendarView.View; }
        }

        public ICollectionView StreamsView
        {
            get { return _StreamsView.View; }
        }

        /// <summary>
        /// Whether shop promotions from the official news feed are listed alongside real news.
        /// </summary>
        public bool ShowNewsShopOffers
        {
            get { return SettingsDataProvider.ShowNewsShopOffers; }
            set
            {
                SettingsDataProvider.ShowNewsShopOffers = value;
                RaisePropertyChanged("ShowNewsShopOffers");
                NewsView.Refresh();
            }
        }

        public DelegateCommand RefreshDataCommand
        {
            get
            {
                if (_RefreshDataCommand == null) _RefreshDataCommand = new DelegateCommand(LoadData);
                return _RefreshDataCommand;
            }
        }

        public DelegateCommand<string> LaunchTrovesaurusCommand
        {
            get
            {
                if (_LaunchTrovesaurusCommand == null) _LaunchTrovesaurusCommand = new DelegateCommand<string>(LaunchTrovesaurus);
                return _LaunchTrovesaurusCommand;
            }
        }

        public DelegateCommand<string> LaunchTrovesaurusLivestreamsCommand
        {
            get
            {
                if (_LaunchTrovesaurusLivestreamsCommand == null) _LaunchTrovesaurusLivestreamsCommand = new DelegateCommand<string>(p => LaunchTrovesaurus(TrovesaurusApi.OnlineStreamsPageUrl));
                return _LaunchTrovesaurusLivestreamsCommand;
            }
        }

        public DelegateCommand<string> LaunchTroveNewsCommand
        {
            get
            {
                if (_LaunchTroveNewsCommand == null) _LaunchTroveNewsCommand = new DelegateCommand<string>(p => LaunchNewsUrl(TroveNewsFeed.NewsPageUrl));
                return _LaunchTroveNewsCommand;
            }
        }

        public DelegateCommand<string> LaunchNewsItemCommand
        {
            get
            {
                if (_LaunchNewsItemCommand == null) _LaunchNewsItemCommand = new DelegateCommand<string>(LaunchNewsUrl);
                return _LaunchNewsItemCommand;
            }
        }

        public DelegateCommand<string> LaunchNewsCategoryCommand
        {
            get
            {
                if (_LaunchNewsCategoryCommand == null) _LaunchNewsCategoryCommand = new DelegateCommand<string>(c => LaunchNewsUrl(TroveNewsFeed.GetCategoryUrl(c)));
                return _LaunchNewsCategoryCommand;
            }
        }

        public DelegateCommand<string> LaunchTrovesaurusCalendarCommand
        {
            get
            {
                if (_LaunchTrovesaurusCalendarCommand == null) _LaunchTrovesaurusCalendarCommand = new DelegateCommand<string>(p => LaunchTrovesaurus(TrovesaurusApi.CalendarPageUrl));
                return _LaunchTrovesaurusCalendarCommand;
            }
        }

        /// <summary>
        /// Opens a trovegame.com page. Kept separate from <see cref="LaunchTrovesaurus"/> so the Trovesaurus mod
        /// loader querystring is not tacked onto another site's URLs.
        /// </summary>
        private void LaunchNewsUrl(string url)
        {
            try { TroveNewsFeed.LaunchUrl(url); }
            catch (Exception ex) { log.Error("Error launching Trove news page", ex); }
        }

        private void LaunchTrovesaurus(string url = null)
        {
            try { TrovesaurusApi.LaunchTrovesaurus(url); }
            catch (Exception ex) { log.Error("Error launching Trovesaurus page", ex); }
        }
    }
}
