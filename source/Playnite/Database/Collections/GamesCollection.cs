using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Playnite.Database
{
    public class GamesCollection : ItemCollection<Game>
    {
        private readonly GameDatabase db;

        public GamesCollection(GameDatabase database, LiteDB.BsonMapper mapper) : base((Game game) =>
        {
            game.IsInstalling = false;
            game.IsUninstalling = false;
            game.IsLaunching = false;
            game.IsRunning = false;
        }, mapper, type: GameDatabaseCollection.Games)
        {
            db = database;
        }

        public static void MapLiteDbEntities(LiteDB.BsonMapper mapper)
        {
            mapper.RegisterType<ReleaseDate>
            (
                (date) => date.Serialize(),
                (bson) => ReleaseDate.Deserialize(bson.AsString)
            );

            mapper.Entity<Game>().
                Id(a => a.Id, false).
                Ignore(a => a.Genres).
                Ignore(a => a.Developers).
                Ignore(a => a.Publishers).
                Ignore(a => a.Tags).
                Ignore(a => a.Features).
                Ignore(a => a.Categories).
                Ignore(a => a.Platforms).
                Ignore(a => a.Series).
                Ignore(a => a.AgeRatings).
                Ignore(a => a.Regions).
                Ignore(a => a.Source).
                Ignore(a => a.ReleaseYear).
                Ignore(a => a.UserScoreRating).
                Ignore(a => a.CommunityScoreRating).
                Ignore(a => a.CriticScoreRating).
                Ignore(a => a.UserScoreGroup).
                Ignore(a => a.CommunityScoreGroup).
                Ignore(a => a.CriticScoreGroup).
                Ignore(a => a.LastActivitySegment).
                Ignore(a => a.AddedSegment).
                Ignore(a => a.ModifiedSegment).
                Ignore(a => a.PlaytimeCategory).
                Ignore(a => a.IsCustomGame).
                Ignore(a => a.InstallationStatus);
        }

        public override Game Add(string itemName)
        {
            throw new NotSupportedException();
        }

        public override Game Add(string itemName, Func<Game, string, bool> existingComparer)
        {
            throw new NotSupportedException();
        }

        public override IEnumerable<Game> Add(List<string> items)
        {
            throw new NotSupportedException();
        }

        public override IEnumerable<Game> Add(List<string> itemsToAdd, Func<Game, string, bool> existingComparer)
        {
            throw new NotSupportedException();
        }

        public override void Add(Game item)
        {
            item.Added = DateTime.Now;
            item.Modified = item.Added;
            base.Add(item);
        }

        public override void Add(IEnumerable<Game> items)
        {
            foreach (var item in items)
            {
                item.Added = DateTime.Now;
                item.Modified = item.Added;
            }

            base.Add(items);
        }

        public override bool Remove(Guid id)
        {
            logger.Debug($"Removing game {id}");
            var item = Get(id);
            var result = base.Remove(id);
            db.RemoveFile(item.Icon);
            db.RemoveFile(item.CoverImage);
            RemoveBackground(item.BackgroundImage);
            return result;
        }

        public override bool Remove(Game item)
        {
            return Remove(item.Id);
        }

        public override bool Remove(IEnumerable<Game> items)
        {
            var toRemove = items.ToList();
            toRemove.ForEach(a => logger.Debug($"Removing game {a.Id}"));
            // Get items from the database in case that passed ones don't have actual metadata.
            var dbItems = toRemove.Select(a => Get(a.Id) ?? throw new Exception($"Item {a.Id} doesn't exists.")).ToList();
            var result = base.Remove(toRemove);
            foreach (var dbItem in dbItems)
            {
                db.RemoveFile(dbItem.Icon);
                db.RemoveFile(dbItem.CoverImage);
                RemoveBackground(dbItem.BackgroundImage);
            }

            return result;
        }

        // Returns actions that remove pictures which are not going to be used by the game after it's updated.
        private IEnumerable<Action> GetPictureCleanup(Game itemToUpdate)
        {
            var dbItem = Get(itemToUpdate.Id);
            if (dbItem is null)
            {
                logger.Error($"Trying to update game that no longer exists {itemToUpdate.Id}");
                // Let it crash afterwards since there are some weird crashes related to this that need further investigation
            }

            if (dbItem.Icon != itemToUpdate.Icon)
            {
                var icon = dbItem.Icon;
                yield return () => db.RemoveFile(icon);
            }

            if (dbItem.CoverImage != itemToUpdate.CoverImage)
            {
                var cover = dbItem.CoverImage;
                yield return () => db.RemoveFile(cover);
            }

            if (dbItem.BackgroundImage != itemToUpdate.BackgroundImage)
            {
                var background = dbItem.BackgroundImage;
                yield return () => RemoveBackground(background);
            }
        }

        // The change is already saved when this is called, so problems with the cache can't be reported as its failure.
        private void RemoveBackground(string background)
        {
            if (background.IsHttpUrl())
            {
                try
                {
                    HttpFileCache.ClearCache(background);
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, $"Failed to remove {background} from cache.");
                }
            }
            else
            {
                db.RemoveFile(background);
            }
        }

        public override void Update(Game itemToUpdate)
        {
            var pictureCleanup = GetPictureCleanup(itemToUpdate).ToList();
            base.Update(itemToUpdate);
            pictureCleanup.ForEach(a => a());
        }

        public override void Update(IEnumerable<Game> itemsToUpdate)
        {
            // Files can be removed only after the change is saved, otherwise games would lose pictures if the update fails.
            var items = itemsToUpdate.ToList();
            var pictureCleanup = items.SelectMany(GetPictureCleanup).ToList();
            base.Update(items);
            pictureCleanup.ForEach(a => a());
        }
    }
}
