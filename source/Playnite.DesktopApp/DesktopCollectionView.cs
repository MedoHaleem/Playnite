using Playnite.Database;
using Playnite.Plugins;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Data;

namespace Playnite.DesktopApp
{
    public class DesktopCollectionView : BaseCollectionView
    {
        public enum GamesViewType
        {
            Standard,
            ListGrouped
        }

        private readonly PlayniteSettings settings;
        private ViewSettings viewSettings;
        private GroupableField? currentGrouping = null;

        private Dictionary<GroupableField, string> groupFields = new Dictionary<GroupableField, string>()
        {
            { GroupableField.Library, nameof(GamesCollectionViewEntry.Library) },
            { GroupableField.Category, nameof(GamesCollectionViewEntry.Category) },
            { GroupableField.Genre, nameof(GamesCollectionViewEntry.Genre) },
            { GroupableField.Developer, nameof(GamesCollectionViewEntry.Developer) },
            { GroupableField.Publisher, nameof(GamesCollectionViewEntry.Publisher) },
            { GroupableField.Tag, nameof(GamesCollectionViewEntry.Tag) },
            { GroupableField.Platform, nameof(GamesCollectionViewEntry.Platform) },
            { GroupableField.Series, nameof(GamesCollectionViewEntry.Serie) },
            { GroupableField.AgeRating, nameof(GamesCollectionViewEntry.AgeRating) },
            { GroupableField.Region, nameof(GamesCollectionViewEntry.Region) },
            { GroupableField.Source, nameof(GamesCollectionViewEntry.Source) },
            { GroupableField.ReleaseYear, nameof(GamesCollectionViewEntry.ReleaseYear) },
            { GroupableField.CompletionStatus, nameof(GamesCollectionViewEntry.CompletionStatus) },
            { GroupableField.UserScore, nameof(GamesCollectionViewEntry.UserScoreGroup) },
            { GroupableField.CommunityScore, nameof(GamesCollectionViewEntry.CommunityScoreGroup) },
            { GroupableField.CriticScore, nameof(GamesCollectionViewEntry.CriticScoreGroup) },
            { GroupableField.LastActivity, nameof(GamesCollectionViewEntry.LastActivitySegment) },
            { GroupableField.RecentActivity, nameof(GamesCollectionViewEntry.RecentActivitySegment) },
            { GroupableField.Added, nameof(GamesCollectionViewEntry.AddedSegment) },
            { GroupableField.Modified, nameof(GamesCollectionViewEntry.ModifiedSegment) },
            { GroupableField.PlayTime, nameof(GamesCollectionViewEntry.PlaytimeCategory) },
            { GroupableField.Feature, nameof(GamesCollectionViewEntry.Feature) },
            { GroupableField.InstallationStatus, nameof(GamesCollectionViewEntry.InstallationState) },
            { GroupableField.Name, nameof(GamesCollectionViewEntry.NameGroup) },
            { GroupableField.InstallDrive, nameof(GamesCollectionViewEntry.InstallDriveGroup) },
            { GroupableField.InstallSize, nameof(GamesCollectionViewEntry.InstallSizeGroup) }
        };

        private Dictionary<GroupableField, Type> groupTypes = new Dictionary<GroupableField, Type>()
        {
            { GroupableField.Category, typeof(Category) },
            { GroupableField.Genre, typeof(Genre) },
            { GroupableField.Developer, typeof(Developer) },
            { GroupableField.Publisher, typeof(Publisher) },
            { GroupableField.Tag, typeof(Tag) },
            { GroupableField.Feature, typeof(GameFeature) },
            { GroupableField.AgeRating, typeof(AgeRating) },
            { GroupableField.Region, typeof(Region) },
            { GroupableField.Platform, typeof(Platform) },
            { GroupableField.Series, typeof(Series) }
        };

        private GamesViewType? viewType = null;
        // Game ID -> all view entries of that game (one per group under ListGrouped).
        // Maintained by hand at every Items mutation site; CollectionChanged can't be used
        // because Items.AddRange only raises Reset.
        private readonly Dictionary<Guid, List<GamesCollectionViewEntry>> entryIndex = new Dictionary<Guid, List<GamesCollectionViewEntry>>();
        public GamesViewType? ViewType
        {
            get => viewType;
            set
            {
                SetViewType(value);
                viewType = value;
            }
        }

        public DesktopCollectionView(
            IGameDatabaseMain database,
            PlayniteSettings settings,
            ExtensionFactory extensions) : base(database, extensions, settings.FilterSettings, settings)
        {
            this.settings = settings;
            Database.Games.ItemCollectionChanged += Database_GamesCollectionChanged;
            Database.Games.ItemUpdated += Database_GameUpdated;
            Database.Platforms.ItemUpdated += Database_PlatformUpdated;
            Database.Genres.ItemUpdated += Genres_ItemUpdated;
            Database.Categories.ItemUpdated += Categories_ItemUpdated;
            Database.AgeRatings.ItemUpdated += AgeRatings_ItemUpdated;
            Database.Companies.ItemUpdated += Companies_ItemUpdated;
            Database.Regions.ItemUpdated += Regions_ItemUpdated;
            Database.Series.ItemUpdated += Series_ItemUpdated;
            Database.Sources.ItemUpdated += Sources_ItemUpdated;
            Database.Tags.ItemUpdated += Tags_ItemUpdated;
            Database.Features.ItemUpdated += Features_ItemUpdated;
            Database.CompletionStatuses.ItemUpdated += CompletionStatuses_ItemUpdated;
            viewSettings = settings.ViewSettings;
            viewSettings.PropertyChanged += ViewSettings_PropertyChanged;
            settings.PropertyChanged += Settings_PropertyChanged;
            using (CollectionView.DeferRefresh())
            {
                SetViewDescriptions();
            };
        }

        public override void Dispose()
        {
            Database.Games.ItemCollectionChanged -= Database_GamesCollectionChanged;
            Database.Games.ItemUpdated -= Database_GameUpdated;
            Database.Platforms.ItemUpdated -= Database_PlatformUpdated;
            Database.Platforms.ItemUpdated -= Database_PlatformUpdated;
            Database.Genres.ItemUpdated -= Genres_ItemUpdated;
            Database.Categories.ItemUpdated -= Categories_ItemUpdated;
            Database.AgeRatings.ItemUpdated -= AgeRatings_ItemUpdated;
            Database.Companies.ItemUpdated -= Companies_ItemUpdated;
            Database.Regions.ItemUpdated -= Regions_ItemUpdated;
            Database.Series.ItemUpdated -= Series_ItemUpdated;
            Database.Sources.ItemUpdated -= Sources_ItemUpdated;
            Database.Tags.ItemUpdated -= Tags_ItemUpdated;
            Database.Features.ItemUpdated -= Features_ItemUpdated;
            Database.CompletionStatuses.ItemUpdated -= CompletionStatuses_ItemUpdated;
            viewSettings.PropertyChanged -= ViewSettings_PropertyChanged;
            settings.PropertyChanged -= Settings_PropertyChanged;
            if (Items.HasItems())
            {
                foreach (var item in Items)
                {
                    item.Dispose();
                }
            }

            entryIndex.Clear();
            base.Dispose();
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PlayniteSettings.FuzzyMatchingInNameFilter))
            {
                Logger.Debug("Refreshing collection view filter.");
                CollectionView.Refresh();
            }
        }

        private void ViewSettings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if ((new string[]
            {
                nameof(ViewSettings.SortingOrder),
                nameof(ViewSettings.GroupingOrder),
                nameof(ViewSettings.SortingOrderDirection)
            }).Contains(e.PropertyName))
            {
                RefreshView();
            }
        }

        protected override bool IsEntryVisible(GamesCollectionViewEntry entry)
        {
            Guid? entryId = null;
            switch (viewSettings.GroupingOrder)
            {
                case GroupableField.Category:
                    entryId = entry.Category?.Id;
                    break;
                case GroupableField.Genre:
                    entryId = entry.Genre?.Id;
                    break;
                case GroupableField.Developer:
                    entryId = entry.Developer?.Id;
                    break;
                case GroupableField.Publisher:
                    entryId = entry.Publisher?.Id;
                    break;
                case GroupableField.Tag:
                    entryId = entry.Tag?.Id;
                    break;
                case GroupableField.Feature:
                    entryId = entry.Feature?.Id;
                    break;
                case GroupableField.Platform:
                    entryId = entry.Platform?.Id;
                    break;
                case GroupableField.Series:
                    entryId = entry.Serie?.Id;
                    break;
                case GroupableField.AgeRating:
                    entryId = entry.AgeRating?.Id;
                    break;
                case GroupableField.Region:
                    entryId = entry.Region?.Id;
                    break;
            }

            return SelectedGroupFilter.IsEntryVisible(settings.FilterSettings, viewSettings.GroupingOrder, entryId);
        }

        public override void RefreshView()
        {
            if (IgnoreViewConfigChanges)
            {
                return;
            }

            Logger.Debug("Updating collection view settings.");

            try
            {
                using (CollectionView.DeferRefresh())
                {
                    CollectionView.GroupDescriptions.Clear();
                    SetViewDescriptions();
                }
            }
            // DeferRefresh very rarely blows up with connection to VirtualizingStackPanel.ExtendViewport
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                Logger.Error(e, "CollectionView.DeferRefresh failed.");
            }
        }

        private void SetViewDescriptions()
        {
            var sortDirection = viewSettings.SortingOrderDirection == SortOrderDirection.Ascending ? ListSortDirection.Ascending : ListSortDirection.Descending;
            switch (viewSettings.GroupingOrder)
            {
                case GroupableField.Category:
                case GroupableField.Genre:
                case GroupableField.Developer:
                case GroupableField.Publisher:
                case GroupableField.Tag:
                case GroupableField.Feature:
                case GroupableField.Platform:
                case GroupableField.Series:
                case GroupableField.AgeRating:
                case GroupableField.Region:
                    ViewType = GamesViewType.ListGrouped;
                    break;
                case GroupableField.None:
                case GroupableField.Library:
                case GroupableField.Source:
                case GroupableField.ReleaseYear:
                case GroupableField.CompletionStatus:
                case GroupableField.UserScore:
                case GroupableField.CriticScore:
                case GroupableField.CommunityScore:
                case GroupableField.LastActivity:
                case GroupableField.RecentActivity:
                case GroupableField.Added:
                case GroupableField.Modified:
                case GroupableField.PlayTime:
                case GroupableField.InstallationStatus:
                case GroupableField.InstallSize:
                case GroupableField.Name:
                    ViewType = GamesViewType.Standard;
                    break;
                case GroupableField.InstallDrive:
                    ViewType = GamesViewType.Standard;
                    break;
                default:
                    throw new Exception("Unknown GroupingOrder");
            }

            currentGrouping = viewSettings.GroupingOrder;
            var sortDescriptions = new List<SortDescription> { new SortDescription(viewSettings.SortingOrder.ToString(), sortDirection) };
            if (viewSettings.SortingOrder != SortOrder.Name)
            {
                sortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
            }

            if (viewSettings.GroupingOrder != GroupableField.None)
            {
                CollectionView.GroupDescriptions.Add(new PropertyGroupDescription(groupFields[viewSettings.GroupingOrder]));
                if (sortDescriptions.First().PropertyName != groupFields[viewSettings.GroupingOrder])
                {
                    var order = ListSortDirection.Ascending;
                    if (viewSettings.GroupingOrder == GroupableField.PlayTime ||
                        viewSettings.GroupingOrder == GroupableField.CommunityScore ||
                        viewSettings.GroupingOrder == GroupableField.CriticScore ||
                        viewSettings.GroupingOrder == GroupableField.UserScore ||
                        viewSettings.GroupingOrder == GroupableField.ReleaseYear)
                    {
                        order = ListSortDirection.Descending;
                    }

                    sortDescriptions.Insert(0, new SortDescription(groupFields[viewSettings.GroupingOrder], order));
                }
            }

            CollectionView.CustomSort = new GamesCollectionViewEntryComparer(sortDescriptions);
        }

        private Guid GetGroupingId(GroupableField orderField, Game sourceGame)
        {
            switch (orderField)
            {
                case GroupableField.Source:
                    return sourceGame.SourceId;
                case GroupableField.CompletionStatus:
                    return sourceGame.CompletionStatusId;
                case GroupableField.None:
                    return Guid.Empty;
                default:
                    throw new Exception("Wrong grouping configuration.");
            }
        }

        private List<Guid> GetGroupingIds(GroupableField orderField, Game sourceGame)
        {
            switch (orderField)
            {
                case GroupableField.Category:
                    return sourceGame.CategoryIds;
                case GroupableField.Genre:
                    return sourceGame.GenreIds;
                case GroupableField.Developer:
                    return sourceGame.DeveloperIds;
                case GroupableField.Publisher:
                    return sourceGame.PublisherIds;
                case GroupableField.Tag:
                    return sourceGame.TagIds;
                case GroupableField.Feature:
                    return sourceGame.FeatureIds;
                case GroupableField.AgeRating:
                    return sourceGame.AgeRatingIds;
                case GroupableField.Platform:
                    return sourceGame.PlatformIds;
                case GroupableField.Region:
                    return sourceGame.RegionIds;
                case GroupableField.Series:
                    return sourceGame.SeriesIds;
                case GroupableField.None:
                    return null;
                default:
                    throw new Exception("Wrong grouping configuration.");
            }
        }

        public void SetViewType(GamesViewType? viewType)
        {
            if (currentGrouping == viewSettings.GroupingOrder)
            {
                return;
            }

            ClearItems();
            switch (viewType)
            {
                case GamesViewType.Standard:
                    Items.AddRange(Database.Games.Select(x => new GamesCollectionViewEntry(x, GetLibraryPlugin(x), settings)));
                    break;

                case GamesViewType.ListGrouped:
                    Items.AddRange(Database.Games.SelectMany(x =>
                    {
                        var entries = new List<GamesCollectionViewEntry>();
                        var ids = GetGroupingIds(viewSettings.GroupingOrder, x);
                        if (ids.HasItems())
                        {
                            foreach (var id in ids)
                            {
                                var newItem = GamesCollectionViewEntry.GetAdvancedGroupedEntry(x, GetLibraryPlugin(x), groupTypes[viewSettings.GroupingOrder], id, Database, settings);
                                if (newItem != null)
                                {
                                    entries.Add(newItem);
                                }
                            }

                            if (entries.Count == 0)
                            {
                                entries.Add(new GamesCollectionViewEntry(x, GetLibraryPlugin(x), settings));
                            }
                        }
                        else
                        {
                            entries.Add(new GamesCollectionViewEntry(x, GetLibraryPlugin(x), settings));
                        }

                        return entries;
                    }));

                    break;
            }

            RebuildEntryIndex();
            this.viewType = viewType;
        }

        private void IndexAdd(GamesCollectionViewEntry entry)
        {
            if (!entryIndex.TryGetValue(entry.Game.Id, out var entries))
            {
                entries = new List<GamesCollectionViewEntry>();
                entryIndex.Add(entry.Game.Id, entries);
            }

            entries.Add(entry);
        }

        private void RebuildEntryIndex()
        {
            entryIndex.Clear();
            foreach (var entry in Items)
            {
                IndexAdd(entry);
            }
        }

        private void ClearItems()
        {
            if (Items.HasItems())
            {
                foreach (var item in Items)
                {
                    item.Dispose();
                }

                Items.Clear();
            }

            entryIndex.Clear();
        }

        private void Database_PlatformUpdated(object sender, ItemUpdatedEventArgs<Platform> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Platform, e,
                a => a.PlatformIds,
                nameof(Game.Platforms));
        }

        private void Genres_ItemUpdated(object sender, ItemUpdatedEventArgs<Genre> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Genre, e,
                a => a.GenreIds,
                nameof(Game.Genres));
        }

        private void Tags_ItemUpdated(object sender, ItemUpdatedEventArgs<Tag> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Tag, e,
                a => a.TagIds,
                nameof(Game.Tags));
        }

        private void Sources_ItemUpdated(object sender, ItemUpdatedEventArgs<GameSource> e)
        {
            DoGroupDbObjectsUpdate(
               GroupableField.Source, e,
               (a, b) => a.SourceId != Guid.Empty && b.Contains(a.SourceId));
        }

        private void Series_ItemUpdated(object sender, ItemUpdatedEventArgs<Series> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Series, e,
                a => a.SeriesIds,
                nameof(Game.Series));
        }

        private void Regions_ItemUpdated(object sender, ItemUpdatedEventArgs<Region> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Region, e,
                a => a.RegionIds,
                nameof(Game.Regions));
        }

        private void Companies_ItemUpdated(object sender, ItemUpdatedEventArgs<Company> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Developer, e,
                a => a.DeveloperIds,
                nameof(Game.Developers));

            DoGroupDbObjectsUpdate(
                GroupableField.Publisher, e,
                a => a.PublisherIds,
                nameof(Game.Publishers));
        }

        private void AgeRatings_ItemUpdated(object sender, ItemUpdatedEventArgs<AgeRating> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.AgeRating, e,
                a => a.AgeRatingIds,
                nameof(Game.AgeRatings));
        }

        private void Categories_ItemUpdated(object sender, ItemUpdatedEventArgs<Category> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Category, e,
                a => a.CategoryIds,
                nameof(Game.Categories));
        }

        private void Features_ItemUpdated(object sender, ItemUpdatedEventArgs<GameFeature> e)
        {
            DoGroupDbObjectsUpdate(
                GroupableField.Feature, e,
                a => a.FeatureIds,
                nameof(Game.Features));
        }

        private void CompletionStatuses_ItemUpdated(object sender, ItemUpdatedEventArgs<CompletionStatus> e)
        {
            DoGroupDbObjectsUpdate(
               GroupableField.CompletionStatus, e,
               (a, b) => a.CompletionStatusId != Guid.Empty && b.Contains(a.CompletionStatusId));
        }

        private void DoGroupDbObjectsUpdate<TItem>(
            GroupableField order,
            ItemUpdatedEventArgs<TItem> updatedItems,
            Func<GamesCollectionViewEntry, List<Guid>> getIds,
            string extraPropNotify = null) where TItem : DatabaseObject
        {
            DoGroupDbObjectsUpdate(
                order,
                updatedItems,
                (a, b) =>
                {
                    var ids = getIds(a);
                    return ids?.Count > 0 && b.Overlaps(ids);
                },
                extraPropNotify);
        }

        private void DoGroupDbObjectsUpdate<TItem>(
            GroupableField order,
            ItemUpdatedEventArgs<TItem> updatedItems,
            Func<GamesCollectionViewEntry, HashSet<Guid>, bool> condition,
            string extraPropNotify = null) where TItem : DatabaseObject
        {
            var updatedIds = new HashSet<Guid>(updatedItems.UpdatedItems.Select(a => a.NewData.Id));
            var doUpdate = false;
            foreach (var item in Items.Where(a => condition(a, updatedIds)))
            {
                doUpdate = true;
                item.OnPropertyChanged(groupFields[order]);
                if (!extraPropNotify.IsNullOrEmpty())
                {
                    item.OnPropertyChanged(extraPropNotify);
                }
            }

            if (doUpdate && viewSettings.GroupingOrder == order)
            {
                Logger.Debug("Refreshing collection view filter.");
                CollectionView.Refresh();
            }
        }

        private bool GetRelevantDataDiffer(Game oldData, Game newData)
        {
            switch (viewSettings.GroupingOrder)
            {
                case GroupableField.None:
                case GroupableField.Library:
                    return false;
                case GroupableField.Category:
                case GroupableField.Genre:
                case GroupableField.Developer:
                case GroupableField.Publisher:
                case GroupableField.Tag:
                case GroupableField.Feature:
                case GroupableField.Platform:
                case GroupableField.Series:
                case GroupableField.AgeRating:
                case GroupableField.Region:
                    return ViewType == GamesViewType.ListGrouped && !GetGroupingIds(viewSettings.GroupingOrder, oldData).IsListEqual(GetGroupingIds(viewSettings.GroupingOrder, newData));
                case GroupableField.Source:
                    return ViewType == GamesViewType.Standard && !GetGroupingId(viewSettings.GroupingOrder, oldData).Equals(GetGroupingId(viewSettings.GroupingOrder, newData));
                case GroupableField.ReleaseYear:
                    return oldData.ReleaseYear != newData.ReleaseYear;
                case GroupableField.CompletionStatus:
                    return ViewType == GamesViewType.Standard && !GetGroupingId(viewSettings.GroupingOrder, oldData).Equals(GetGroupingId(viewSettings.GroupingOrder, newData));
                case GroupableField.UserScore:
                    return oldData.UserScore != newData.UserScore;
                case GroupableField.CriticScore:
                    return oldData.CriticScore != newData.CriticScore;
                case GroupableField.CommunityScore:
                    return oldData.CommunityScore != newData.CommunityScore;
                case GroupableField.LastActivity:
                    return oldData.LastActivity != newData.LastActivity;
                case GroupableField.RecentActivity:
                    return oldData.RecentActivity != newData.RecentActivity;
                case GroupableField.Added:
                    return oldData.Added != newData.Added;
                case GroupableField.Modified:
                    return oldData.Modified != newData.Modified;
                case GroupableField.PlayTime:
                    return oldData.Playtime != newData.Playtime;
                case GroupableField.InstallationStatus:
                    return oldData.IsInstalled != newData.IsInstalled;
                case GroupableField.Name:
                    return oldData.Name != newData.Name || oldData.SortingName != newData.SortingName;
                case GroupableField.InstallDrive:
                    return oldData.IsInstalled != newData.IsInstalled || oldData.InstallDirectory != newData.InstallDirectory;
                case GroupableField.InstallSize:
                    return oldData.InstallSize != newData.InstallSize;
                default:
                    throw new Exception("Unknown GroupableField");
            }
        }

        private void Database_GameUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            var refreshList = new List<Game>();
            foreach (var update in args.UpdatedItems)
            {
                if (entryIndex.TryGetValue(update.NewData.Id, out var existingItems) && existingItems.Count > 0)
                {
                    if (GetRelevantDataDiffer(update.OldData, update.NewData))
                    {
                        refreshList.Add(update.NewData);
                    }
                    else
                    {
                        foreach (var existingItem in existingItems)
                        {
                            // Forces CollectionView to re-sort items without full list refresh.
                            try
                            {
                                Items.OnItemMoved(existingItem, 0, 0);
                            }
                            catch (Exception e)
                            {
                                // Another weird and rare "out of range" bug in System.Windows.Data.CollectionView.OnCollectionChanged.
                                // No idea why it's happening.
                                Logger.Error(e, "Items.OnItemMoved failed.");
                            }
                        }
                    }
                }
            }

            if (refreshList.Count > 0)
            {
                Database_GamesCollectionChanged(this, new ItemCollectionChangedEventArgs<Game>(refreshList, refreshList));
            }
        }

        private void Database_GamesCollectionChanged(object sender, ItemCollectionChangedEventArgs<Game> args)
        {
            // DO NOT use *Range methods for "Items" object.
            // It can throw weird exceptions in virtualization panel, directly in WPF (without known fix from MS).
            // https://github.com/JosefNemec/Playnite/issues/796

            if (args.RemovedItems.Count > 0)
            {
                foreach (var removedGame in args.RemovedItems)
                {
                    if (entryIndex.TryGetValue(removedGame.Id, out var toRemove))
                    {
                        entryIndex.Remove(removedGame.Id);
                        foreach (var item in toRemove)
                        {
                            item.Dispose();
                            Items.Remove(item);
                        }
                    }
                }
            }

            var addList = new List<GamesCollectionViewEntry>();
            foreach (var game in args.AddedItems)
            {
                switch (ViewType)
                {
                    case GamesViewType.Standard:
                        addList.Add(new GamesCollectionViewEntry(game, GetLibraryPlugin(game), settings));
                        break;

                    case GamesViewType.ListGrouped:
                        var entries = new List<GamesCollectionViewEntry>();
                        var ids = GetGroupingIds(viewSettings.GroupingOrder, game);
                        if (ids.HasItems())
                        {
                            foreach (var id in ids)
                            {
                                var newItem = GamesCollectionViewEntry.GetAdvancedGroupedEntry(game, GetLibraryPlugin(game), groupTypes[viewSettings.GroupingOrder], id, Database, settings);
                                if (newItem != null)
                                {
                                    entries.Add(newItem);
                                }
                            }

                            if (entries.Count == 0)
                            {
                                entries.Add(new GamesCollectionViewEntry(game, GetLibraryPlugin(game), settings));
                            }
                        }
                        else
                        {
                            entries.Add(new GamesCollectionViewEntry(game, GetLibraryPlugin(game), settings));
                        }

                        addList.AddRange(entries);
                        break;
                }
            }

            if (addList.Count > 0)
            {
                foreach (var item in addList)
                {
                    Items.Add(item);
                    IndexAdd(item);
                }
            }
        }
    }
}
