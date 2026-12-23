using Playnite.SDK.Models;
using Playnite.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Playnite.Common;

namespace Playnite.Database
{
    public partial class GameDatabase : IGameDatabaseMain, IDisposable
    {
        public bool GetGameMatchesFilter(Game game, FilterPresetSettings filterSettings)
        {
            return GetGameMatchesFilter(game, FilterSettings.FromSdkFilterSettings(filterSettings), false);
        }

        public IEnumerable<Game> GetFilteredGames(FilterPresetSettings filterSettings)
        {
            return GetFilteredGames(FilterSettings.FromSdkFilterSettings(filterSettings), false);
        }

        public bool GetGameMatchesFilter(Game game, FilterPresetSettings filterSettings, bool useFuzzyNameMatch)
        {
            return GetGameMatchesFilter(game, FilterSettings.FromSdkFilterSettings(filterSettings), useFuzzyNameMatch);
        }

        public IEnumerable<Game> GetFilteredGames(FilterPresetSettings filterSettings, bool useFuzzyNameMatch)
        {
            return GetFilteredGames(FilterSettings.FromSdkFilterSettings(filterSettings), useFuzzyNameMatch);
        }

        public bool GetGameMatchesFilter(Game game, FilterSettings filterSettings, bool useFuzzyNameMatch)
        {
            if (filterSettings == null)
            {
                return new FilterMatcher(filterSettings, useFuzzyNameMatch).Match(game);
            }

            // FilterMatcher reads the settings live, so a matcher cached per settings instance
            // stays valid when those settings are mutated in place.
            return filterMatcherCache.GetValue(filterSettings, s => new FilterMatcherCache(s)).Get(useFuzzyNameMatch).Match(game);
        }

        // Weak keys: SDK overloads create a fresh FilterSettings per call, those must not be kept alive.
        private readonly ConditionalWeakTable<FilterSettings, FilterMatcherCache> filterMatcherCache = new ConditionalWeakTable<FilterSettings, FilterMatcherCache>();

        private class FilterMatcherCache
        {
            private readonly FilterSettings filterSettings;
            private volatile FilterMatcher nonFuzzy;
            private volatile FilterMatcher fuzzy;

            public FilterMatcherCache(FilterSettings filterSettings)
            {
                this.filterSettings = filterSettings;
            }

            public FilterMatcher Get(bool useFuzzyNameMatch)
            {
                if (useFuzzyNameMatch)
                {
                    return fuzzy ?? (fuzzy = new FilterMatcher(filterSettings, true));
                }

                return nonFuzzy ?? (nonFuzzy = new FilterMatcher(filterSettings, false));
            }
        }

        public IEnumerable<Game> GetFilteredGames(FilterSettings filterSettings, bool useFuzzyNameMatch)
        {
            var fm = new FilterMatcher(filterSettings, useFuzzyNameMatch);
            foreach (var game in Games)
            {
                if (fm.Match(game))
                {
                    yield return game;
                }
            }
        }
    }

    internal class FilterMatcher
    {
        private readonly FilterSettings filterSettings;
        private readonly bool useFuzzyNameMatch;

        public FilterMatcher(FilterSettings filterSettings, bool useFuzzyNameMatch)
        {
            this.filterSettings = filterSettings;
            this.useFuzzyNameMatch = useFuzzyNameMatch;
        }

        public bool Match(Game game)
        {
            if (!MatchInstallStatus(game))
                return false;

            if (!MatchFavorite(game))
                return false;

            if (!MatchHidden(game))
                return false;

            if (!MatchLibrary(game))
                return false;

            if (!MatchName(game))
                return false;

            if (!MatchReleaseYear(game))
                return false;

            if (!MatchPlaytime(game))
                return false;

            if (!MatchInstallSize(game))
                return false;

            if (!MatchVersion(game))
                return false;

            if (!MatchCompletionStatus(game))
                return false;

            if (!MatchLastActivity(game))
                return false;

            if (!MatchRecentActivity(game))
                return false;

            if (!MatchDateAdded(game))
                return false;

            if (!MatchDateModified(game))
                return false;

            if (!MatchUserScore(game))
                return false;

            if (!MatchCommunityScore(game))
                return false;

            if (!MatchCriticScore(game))
                return false;

            if (!MatchSeries(game))
                return false;

            if (!MatchRegions(game))
                return false;

            if (!MatchSource(game))
                return false;

            if (!MatchAgeRatings(game))
                return false;

            if (!MatchGenres(game))
                return false;

            if (!MatchPlatforms(game))
                return false;

            if (!MatchPublishers(game))
                return false;

            if (!MatchDevelopers(game))
                return false;

            if (!MatchCategories(game))
                return false;

            if (!MatchTags(game))
                return false;

            if (!MatchFeatures(game))
                return false;

            return true;
        }

        private bool MatchInstallStatus(Game game)
        {
            if (filterSettings.IsInstalled == filterSettings.IsUnInstalled)
                return true;

            if (filterSettings.IsInstalled && game.IsInstalled)
                return true;

            if (filterSettings.IsUnInstalled && !game.IsInstalled)
                return true;

            return false;
        }

        private bool MatchFavorite(Game game) => !filterSettings.Favorite || (filterSettings.Favorite && game.Favorite);

        private bool MatchHidden(Game game) => filterSettings.Hidden == game.Hidden;

        private bool MatchLibrary(Game game)
        {
            if (filterSettings.Library?.IsSet != true)
                return true;

            return filterSettings.Library.Ids.Contains(game.PluginId);
        }

        private bool MatchName(Game game)
        {
            if (filterSettings.Name.IsNullOrEmpty())
            {
                return true;
            }

            if (game.Name.IsNullOrEmpty())
            {
                return false;
            }

            if (filterSettings.Name.Length >= 2 && filterSettings.Name[0] == '^')
            {
                return game.GetNameGroup() == filterSettings.Name[1];
            }

            // ! forces exact match and is not part of the searched text.
            var forceExactMatch = filterSettings.Name[0] == '!';
            if (!useFuzzyNameMatch || forceExactMatch)
            {
                var searchText = forceExactMatch ? filterSettings.Name.Substring(1) : filterSettings.Name;
                return game.Name.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            return SearchViewModel.MatchTextFilter(filterSettings.Name, game.Name, true);
        }

        private bool MatchReleaseYear(Game game)
        {
            if (filterSettings.ReleaseYear?.IsSet != true)
                return true;

            if (game.ReleaseDate == null)
            {
                return filterSettings.ReleaseYear.Values.Contains(FilterSettings.MissingFieldString);
            }

            return filterSettings.ReleaseYear.Values.Contains(game.ReleaseYear.ToString());
        }

        private bool MatchPlaytime(Game game) => MatchEnumField(filterSettings.PlayTime, game, g => (int)g.PlaytimeCategory);

        private bool MatchInstallSize(Game game) => MatchEnumField(filterSettings.InstallSize, game, g => (int)g.InstallSizeGroup);

        private bool MatchVersion(Game game)
        {
            if (filterSettings.Version.IsNullOrEmpty())
                return true;

            return game.Version?.Contains(filterSettings.Version, StringComparison.OrdinalIgnoreCase) == true;
        }

        private bool MatchCompletionStatus(Game game) => IsFilterMatchingSingle(filterSettings.CompletionStatuses, game.CompletionStatusId, game, g => g.CompletionStatus);

        private bool MatchLastActivity(Game game) => MatchEnumField(filterSettings.LastActivity, game, g => (int)g.LastActivitySegment);

        private bool MatchRecentActivity(Game game) => MatchEnumField(filterSettings.RecentActivity, game, g => (int)g.RecentActivitySegment);

        private bool MatchDateAdded(Game game) => MatchEnumField(filterSettings.Added, game, g => (int)g.AddedSegment);

        private bool MatchDateModified(Game game) => MatchEnumField(filterSettings.Modified, game, g => (int)g.ModifiedSegment);

        private bool MatchUserScore(Game game) => IsScoreFilterMatching(filterSettings.UserScore, game.UserScoreGroup);

        private bool MatchCommunityScore(Game game) => IsScoreFilterMatching(filterSettings.CommunityScore, game.CommunityScoreGroup);

        private bool MatchCriticScore(Game game) => IsScoreFilterMatching(filterSettings.CriticScore, game.CriticScoreGroup);

        private bool MatchSeries(Game game) => IsFilterMatchingList(filterSettings.Series, game.SeriesIds, game, g => g.Series);

        private bool MatchRegions(Game game) => IsFilterMatchingList(filterSettings.Region, game.RegionIds, game, g => g.Regions);

        private bool MatchSource(Game game) => IsFilterMatchingSingle(filterSettings.Source, game.SourceId, game, g => g.Source);

        private bool MatchAgeRatings(Game game) => IsFilterMatchingList(filterSettings.AgeRating, game.AgeRatingIds, game, g => g.AgeRatings);

        private bool MatchGenres(Game game) => IsFilterMatchingList(filterSettings.Genre, game.GenreIds, game, g => g.Genres);

        private bool MatchPlatforms(Game game) => IsFilterMatchingList(filterSettings.Platform, game.PlatformIds, game, g => g.Platforms);

        private bool MatchPublishers(Game game) => IsFilterMatchingList(filterSettings.Publisher, game.PublisherIds, game, g => g.Publishers);

        private bool MatchDevelopers(Game game) => IsFilterMatchingList(filterSettings.Developer, game.DeveloperIds, game, g => g.Developers);

        private bool MatchCategories(Game game) => IsFilterMatchingList(filterSettings.Category, game.CategoryIds, game, g => g.Categories);

        private bool MatchTags(Game game) => IsFilterMatchingList(filterSettings.Tag, game.TagIds, game, g => g.Tags);

        private bool MatchFeatures(Game game) => IsFilterMatchingList(filterSettings.Feature, game.FeatureIds, game, g => g.Features);

        // Value is only resolved when the filter is set, date segments are too expensive to calculate for every game.
        private static bool MatchEnumField(EnumFilterItemProperties enumFilter, Game game, Func<Game, int> valueSelector)
        {
            if (enumFilter?.IsSet != true)
                return true;

            return enumFilter.Values.Contains(valueSelector(game));
        }

        /// <summary>
        /// Match a filter dropdown selection to a field that has 1 possible value (OR filtering logic)
        /// </summary>
        /// <param name="filter"></param>
        /// <param name="idData"></param>
        /// <param name="game"></param>
        /// <param name="objectSelector">Resolves the related object, only invoked for text filters</param>
        /// <returns></returns>
        private static bool IsFilterMatchingSingle(IdItemFilterItemProperties filter, Guid idData, Game game, Func<Game, DatabaseObject> objectSelector)
        {
            if (filter == null || !filter.IsSet)
            {
                return true;
            }

            if (!filter.Text.IsNullOrEmpty())
            {
                // Resolve related object only when text matching actually needs it
                var objectData = objectSelector(game);
                if (objectData == null)
                {
                    return false;
                }

                return filter.Texts.ContainsPartOfString(objectData.Name);
            }

            if (filter.Ids.HasItems())
            {
                var match = filter.Ids.Contains(idData);
                // This is to fix dumb decision to make default "None" completion status as Max Guid value, so it breaks "None" filter,
                // until you manually adding a game and assign "real" none value. #4406
                if (!match && idData == Constants.MaxGuidVal)
                    return filter.Ids.Contains(Guid.Empty);

                return match;
            }

            return true;
        }

        /// <summary>
        /// Match a filter dropdown selection to a field that has multiple possible values
        /// </summary>
        /// <param name="filter"></param>
        /// <param name="gamePropertyIds"></param>
        /// <param name="game"></param>
        /// <param name="objectsSelector">Resolves the related objects, only invoked for text filters</param>
        /// <returns></returns>
        private bool IsFilterMatchingList(IdItemFilterItemProperties filter, List<Guid> gamePropertyIds, Game game, Func<Game, IReadOnlyCollection<DatabaseObject>> objectsSelector)
        {
            if (filter == null || !filter.IsSet)
            {
                return true;
            }

            if (!filter.Text.IsNullOrEmpty())
            {
                // Resolve related objects only when text matching actually needs them
                var gamePropertyObjects = objectsSelector(game);
                if (gamePropertyObjects == null)
                {
                    return false;
                }

                bool gameHasItemWithStringMatch(string t)
                {
                    return gamePropertyObjects.Any(o => o.Name.Contains(t, StringComparison.InvariantCultureIgnoreCase));
                }

                if (filterSettings.UseAndFilteringStyle)
                {
                    return filter.Texts.All(gameHasItemWithStringMatch);
                }
                else
                {
                    return filter.Texts.Any(gameHasItemWithStringMatch);
                }
            }

            if (filter.Ids.HasItems())
            {
                bool gameHasItemWithIdMatch(Guid filterId)
                {
                    if (filterId == Guid.Empty)
                    {
                        return gamePropertyIds == null || gamePropertyIds.Count == 0;
                    }

                    return gamePropertyIds?.Contains(filterId) == true;
                }

                if (filterSettings.UseAndFilteringStyle)
                {
                    return filter.Ids.All(gameHasItemWithIdMatch);
                }
                else
                {
                    return filter.Ids.Any(gameHasItemWithIdMatch);
                }
            }

            return true;
        }

        private static bool IsScoreFilterMatching(EnumFilterItemProperties filter, ScoreGroup score)
        {
            if (filter?.IsSet != true)
                return true;

            return filter.Values?.Contains((int)score) == true;
        }
    }
}