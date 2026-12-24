using LiteDB;
using Playnite.SDK;
using Playnite.SDK.Models;
using SqlNado;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Playnite.Database
{
    internal interface IStoredCollection
    {
        void InitializeCollection(string path);
        void Preload(string path);
        void DropPreloaded();
    }

    internal class StorageFile : FileDiskService, IDiskService
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        // Is set when a page of the file is written, which is not the case if the disk fails before that (when it's full for example).
        public bool IsChanged { get; set; }

        public StorageFile(string path) : base(path, new LiteDB.FileOptions { FileMode = LiteDB.FileMode.Exclusive })
        {
        }

        public override void WritePage(uint pageID, byte[] buffer)
        {
            IsChanged = true;
            base.WritePage(pageID, buffer);
        }

        // This only makes the file shorter after everything is already saved. LiteDB ignores what is left there, so it's not an error.
        public new void ClearJournal(uint lastPageID)
        {
            try
            {
                base.ClearJournal(lastPageID);
            }
            catch (IOException e)
            {
                logger.Warn(e, "Failed to remove journal from the storage file.");
            }
        }
    }

    // We currently use LiteDB for permanent storage.
    // We don't use latest LiteDB 5, but instead latest LiteDB 4, because V5 has some issues:
    //  - doesn't allow disabling of memory cache (which in our case just wastes memory)
    //  - write speeds are slower
    public class ItemCollection<TItem> : IItemCollection<TItem>, IStoredCollection where TItem : DatabaseObject
    {
        class EventBufferHandler<T> : IDisposable where T : DatabaseObject
        {
            private IItemCollection<T> collection;

            public EventBufferHandler(IItemCollection<T> collection)
            {
                this.collection = collection;
                collection.BeginBufferUpdate();
            }

            public void Dispose()
            {
                collection.EndBufferUpdate();
            }
        }

        private class PreloadedStorage
        {
            public string Path { get; set; }
            public StorageFile File { get; set; }
            public LiteDatabase Db { get; set; }
            public LiteCollection<TItem> Collection { get; set; }
            public List<TItem> Items { get; set; }
        }

        public ILogger logger = LogManager.GetLogger(typeof(TItem).Name + "_coll");
        private readonly object collectionLock = new object();
        private string storagePath;
        private readonly Action<TItem> initMethod;
        private bool isEventBufferEnabled = false;
        private int bufferDepth = 0;
        private List<TItem> AddedItemsEventBuffer = new List<TItem>();
        private List<TItem> RemovedItemsEventBuffer = new List<TItem>();
        private Dictionary<Guid, ItemUpdateEvent<TItem>> ItemUpdatesEventBuffer = new Dictionary<Guid, ItemUpdateEvent<TItem>>();
        private readonly bool isPersistent = true;
        internal LiteDatabase liteDb { get; private set; }
        private LiteCollection<TItem> liteCollection;
        private StorageFile storageFile;
        private BsonMapper mapper;
        private PreloadedStorage preloaded;
        private ExceptionDispatchInfo storageError;
        // Passed to Add when adding by metadata name so it knows that it can use nameLookup. The lookup can't be done before calling
        // that Add because collections that don't support adding by name override it to throw, even if the name already exists.
        private static readonly Func<TItem, string, bool> fieldNameComparer = GameFieldComparer.FieldEquals;
        // Normalized name -> item that the last full search returned for it. This is only a shortcut, results are always
        // checked against current item data and anything not found here goes through full search.
        private readonly ConcurrentDictionary<string, TItem> nameLookup = new ConcurrentDictionary<string, TItem>(StringComparer.InvariantCultureIgnoreCase);

        public ConcurrentDictionary<Guid, TItem> Items { get; }

        public int Count => Items.Count;

        public bool IsReadOnly => false;

        public GameDatabaseCollection CollectionType { get; } = GameDatabaseCollection.Uknown;

        public TItem this[Guid id]
        {
            get => Get(id);
            set
            {
                new NotSupportedException();
            }
        }

        public event EventHandler<ItemCollectionChangedEventArgs<TItem>> ItemCollectionChanged;

        public event EventHandler<ItemUpdatedEventArgs<TItem>> ItemUpdated;

        internal bool IsEventsEnabled { get; set; } = true;

        public ItemCollection(BsonMapper mapper, bool isPersistent = true, GameDatabaseCollection type = GameDatabaseCollection.Uknown)
        {
            this.isPersistent = isPersistent;
            this.mapper = mapper;
            Items = new ConcurrentDictionary<Guid, TItem>();
            CollectionType = type;
        }

        public ItemCollection(Action<TItem> initMethod, BsonMapper mapper, bool isPersistent = true, GameDatabaseCollection type = GameDatabaseCollection.Uknown) : this(mapper, isPersistent, type)
        {
            this.initMethod = initMethod;
        }

        public ItemCollection(string path, BsonMapper mapper, GameDatabaseCollection type = GameDatabaseCollection.Uknown)
        {
            this.isPersistent = true;
            this.mapper = mapper;
            Items = new ConcurrentDictionary<Guid, TItem>();
            InitializeCollection(path);
            CollectionType = type;
        }

        public void Dispose()
        {
            DropPreloaded();
            liteDb?.Dispose();
        }

        private void OpenStorage(string path, out StorageFile file, out LiteDatabase db, out LiteCollection<TItem> collection)
        {
            file = new StorageFile(path + ".db");
            // Cache would make updates about two times faster, but it's not safe. If saving of an item fails before anything is written,
            // LiteDB can leave a page with only a half of the change in the cache and saves it together with the next item.
            db = new LiteDatabase(file, mapper, cacheSize: 0);
            try
            {
                collection = db.GetCollection<TItem>();
                collection.EnsureIndex(a => a.Id, true);
            }
            catch
            {
                db.Dispose();
                throw;
            }
        }

        private List<TItem> ReadStorage(LiteDatabase db, LiteCollection<TItem> collection)
        {
            var items = new List<TItem>();
            // LiteDB reads and deserializes items inside of this enumerator, so processing them on more threads only adds overhead.
            foreach (var item in collection.FindAll())
            {
                if (item != null)
                {
                    initMethod?.Invoke(item);
                    items.Add(item);
                }
            }

            // Also try to load other collection to see if db is corrupted
            foreach (var collName in db.GetCollectionNames().Where(a => a != collection.Name))
            {
                var coll = db.GetCollection(collName);
                // One these would fail for known corruptions
                coll.Count();
                coll.FindAll().ToList();
            }

            return items;
        }

        /// <summary>
        /// Reads stored items ahead of time so that <see cref="InitializeCollection"/> with the same path doesn't have to.
        /// Nothing from it is visible in the collection until then. Never repairs or creates anything, throws if data can't be read.
        /// </summary>
        void IStoredCollection.Preload(string path)
        {
            if (!string.IsNullOrEmpty(storagePath))
            {
                throw new Exception("Collection already initialized.");
            }

            DropPreloaded();
            if (!File.Exists(path + ".db"))
            {
                return;
            }

            OpenStorage(path, out var file, out var db, out var collection);
            try
            {
                preloaded = new PreloadedStorage
                {
                    Path = path,
                    File = file,
                    Db = db,
                    Collection = collection,
                    Items = ReadStorage(db, collection)
                };
            }
            catch
            {
                db.Dispose();
                throw;
            }
        }

        void IStoredCollection.DropPreloaded()
        {
            DropPreloaded();
        }

        private void DropPreloaded()
        {
            preloaded?.Db.Dispose();
            preloaded = null;
        }

        public void InitializeCollection(string path)
        {
            if (!string.IsNullOrEmpty(storagePath))
            {
                throw new Exception("Collection already initialized.");
            }

            storagePath = path;
            // This fixes an issue where people mess up their library with custom scripts
            // which create collection files instead of directories :|
            if (File.Exists(storagePath))
            {
                File.Delete(storagePath);
            }

            if (preloaded?.Path == path)
            {
                storageFile = preloaded.File;
                liteDb = preloaded.Db;
                liteCollection = preloaded.Collection;
                preloaded.Items.ForEach(a => Items.TryAdd(a.Id, a));
                preloaded = null;
                return;
            }

            DropPreloaded();
            var dbPath = path + ".db";
            void openDb()
            {
                OpenStorage(path, out var file, out var db, out var collection);
                storageFile = file;
                liteDb = db;
                liteCollection = collection;
            }

            void loadCollections()
            {
                ReadStorage(liteDb, liteCollection).ForEach(a => Items.TryAdd(a.Id, a));
            }

            openDb();

            try
            {
                loadCollections();
            }
            catch (Exception liteEx) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                logger.Error(liteEx, $"DB file {dbPath} is most likely damaged, trying to repair.");
                Items.Clear();
                liteDb.Dispose();

                var backupPath = dbPath + ".backup";
                File.Copy(dbPath, backupPath, true);

                try
                {
                    var oldData = new Dictionary<string, List<BsonDocument>>();
                    using (var dbStream = File.OpenRead(dbPath))
                    {
                        var reader = new LiteDBConversion.FileReaderV7(dbStream, null);
                        foreach (var coll in reader.GetCollections())
                        {
                            oldData.Add(coll, reader.GetDocuments(coll).ToList());
                        }
                    }

                    File.Delete(dbPath);
                    using (var db = new LiteDatabase($"Filename={dbPath};Mode=Exclusive;Cache Size=0"))
                    {
                        foreach (var collName in oldData.Keys)
                        {
                            db.GetCollection(collName).InsertBulk(oldData[collName]);
                        }
                    }

                    openDb();
                    loadCollections();
                    logger.Debug($"{dbPath} restored successfully.");
                }
                catch (Exception resExc)
                {
                    logger.Error(resExc, "Failed to restore data from damaged db file.");
                    File.Delete(dbPath);
                    File.Move(backupPath, dbPath);
                }
            }
        }

        internal string GetItemFilePath(Guid id)
        {
            return Path.Combine(storagePath, $"{id.ToString()}.json");
        }

        /// <summary>
        /// Everything that changes content of the storage has to be called via this method.
        /// If the disk fails after a part of the change was written, LiteDB repairs the file from its journal, but only when the file
        /// is opened again. Any other write before that would overwrite the journal and make the damage permanent,
        /// so they all fail with the original error.
        /// </summary>
        /// <remarks>
        /// Never add, update or remove more items in one transaction, although that would be several times faster. LiteDB writes pages
        /// in no fixed order and has no copy of pages that become empty. If a bigger transaction is interrupted, many items or the whole
        /// library can be lost, even those that were not part of it. That's much less likely with one transaction per item.
        /// </remarks>
        private protected void WriteStorage(Action write)
        {
            lock (collectionLock)
            {
                storageError?.Throw();
                storageFile.IsChanged = false;
                try
                {
                    write();
                }
                catch (Exception e) when (storageFile.IsChanged)
                {
                    logger.Error(e, "Failed to write to the storage, nothing else will be saved until it's opened again.");
                    storageError = ExceptionDispatchInfo.Capture(e);
                    throw;
                }
            }
        }

        internal void SaveItemData(TItem item)
        {
            WriteStorage(() => liteCollection.Upsert(item));
        }

        internal TItem GetItemData(Guid id)
        {
            return liteCollection.FindById(id);
        }

        public TItem Get(Guid id)
        {
            if (Items.TryGetValue(id, out var item))
            {
                return item;
            }
            else
            {
                return null;
            }
        }

        public bool ContainsItem(Guid id)
        {
            return Items?.ContainsKey(id) == true;
        }

        public List<TItem> Get(IList<Guid> ids)
        {
            var items = new List<TItem>(ids.Count);
            foreach (var id in ids)
            {
                var item = Get(id);
                if (item != null)
                {
                    items.Add(item);
                }
            }

            return items;
        }

        private TItem FindByFieldName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return this.FirstOrDefault(a => string.IsNullOrEmpty(a.Name));
            }

            var normalizedName = GameFieldComparer.Normalize(name);
            bool isMatch(TItem item) =>
                !string.IsNullOrEmpty(item.Name) &&
                string.Equals(GameFieldComparer.Normalize(item.Name), normalizedName, StringComparison.InvariantCultureIgnoreCase);

            if (nameLookup.TryGetValue(normalizedName, out var knownItem) && ReferenceEquals(Get(knownItem.Id), knownItem) && isMatch(knownItem))
            {
                return knownItem;
            }

            var existingItem = this.FirstOrDefault(isMatch);
            if (existingItem != null)
            {
                nameLookup[normalizedName] = existingItem;
            }

            return existingItem;
        }

        // Item that starts using some name might be found sooner by full search than the one we remember for that name.
        private void ForgetFieldName(TItem item)
        {
            if (!nameLookup.IsEmpty && !string.IsNullOrEmpty(item.Name))
            {
                nameLookup.TryRemove(GameFieldComparer.Normalize(item.Name), out _);
            }
        }

        public virtual TItem GetOrGenerate(MetadataProperty property)
        {
            if (property is MetadataNameProperty nameProp)
            {
                var existingItem = FindByFieldName(nameProp.Name);
                if (existingItem != null)
                {
                    return existingItem;
                }
                else
                {
                    return typeof(TItem).CrateInstance<TItem>(nameProp.Name);
                }
            }
            else if (property is MetadataIdProperty idProp)
            {
                return this[idProp.Id];
            }

            throw new NotSupportedException($"{property.GetType()} property type is not supported in this collection.");
        }

        public virtual IEnumerable<TItem> GetOrGenerate(IEnumerable<MetadataProperty> properties)
        {
            var res = new List<TItem>();
            foreach (var property in properties)
            {
                res.Add(GetOrGenerate(property));
            }

            return res;
        }

        public virtual TItem Add(MetadataProperty property)
        {
            if (property is MetadataNameProperty nameProp)
            {
                return Add(nameProp.Name, fieldNameComparer);
            }
            else if (property is MetadataIdProperty idProp)
            {
                return this[idProp.Id];
            }

            throw new NotSupportedException($"{property.GetType()} property type is not supported in this collection.");
        }

        public virtual IEnumerable<TItem> Add(IEnumerable<MetadataProperty> properties)
        {
            var res = new List<TItem>();
            foreach (var property in properties)
            {
                res.Add(Add(property));
            }

            return res;
        }

        public virtual TItem Add(string itemName, Func<TItem, string, bool> existingComparer)
        {
            if (string.IsNullOrEmpty(itemName)) throw new ArgumentNullException(nameof(itemName));
            var existingItem = ReferenceEquals(existingComparer, fieldNameComparer) ?
                FindByFieldName(itemName) :
                this.FirstOrDefault(a => existingComparer(a, itemName));
            if (existingItem != null)
            {
                return existingItem;
            }
            else
            {
                var newItem = typeof(TItem).CrateInstance<TItem>(itemName);
                Add(newItem);
                return newItem;
            }
        }

        public virtual TItem Add(string itemName)
        {
            return Add(itemName, (existingItem, newName) => existingItem.Name?.Equals(newName, StringComparison.InvariantCultureIgnoreCase) == true);
        }

        public virtual IEnumerable<TItem> Add(List<string> itemsToAdd, Func<TItem, string, bool> existingComparer)
        {
            var res = new List<TItem>();
            var toAdd = new List<TItem>();
            foreach (var itemName in itemsToAdd)
            {
                var existingItem = this.FirstOrDefault(a => existingComparer(a, itemName));
                if (existingItem != null)
                {
                    res.Add(existingItem);
                }
                else
                {
                    var newItem = typeof(TItem).CrateInstance<TItem>(itemName);
                    toAdd.Add(newItem);
                    res.Add(newItem);
                }
            }

            if (toAdd?.Any() == true)
            {
                Add(toAdd);
            }

            return res;
        }

        public virtual IEnumerable<TItem> Add(List<string> itemsToAdd)
        {
            return Add(itemsToAdd, (existingItem, newName) => existingItem.Name?.Equals(newName, StringComparison.InvariantCultureIgnoreCase) == true);
        }

        public virtual void Add(TItem itemToAdd)
        {
            if (Items.ContainsKey(itemToAdd.Id))
            {
                throw new Exception($"Item {itemToAdd.Id} already exists.");
            }

            lock (collectionLock)
            {
                if (isPersistent)
                {
                    SaveItemData(itemToAdd);
                }

                Items.TryAdd(itemToAdd.Id, itemToAdd);
                ForgetFieldName(itemToAdd);
            }

            OnCollectionChanged(new List<TItem>() { itemToAdd }, new List<TItem>());
        }

        public virtual void Add(IEnumerable<TItem> itemsToAdd)
        {
            if (itemsToAdd?.Any() != true)
            {
                return;
            }

            var newItems = itemsToAdd.ToList();
            lock (collectionLock)
            {
                foreach (var item in newItems)
                {
                    if (Items.ContainsKey(item.Id))
                    {
                        throw new Exception($"Item {item.Id} already exists.");
                    }

                    if (isPersistent)
                    {
                        SaveItemData(item);
                    }

                    Items.TryAdd(item.Id, item);
                    ForgetFieldName(item);
                }
            }

            OnCollectionChanged(newItems, new List<TItem>());
        }

        public virtual bool Remove(Guid id)
        {
            var item = Get(id);
            if (item == null)
            {
                throw new Exception($"Item {id} doesn't exists.");
            }

            lock (collectionLock)
            {
                if (isPersistent)
                {
                    WriteStorage(() => liteCollection.Delete(id));
                }

                Items.TryRemove(id, out var removed);
            }

            OnCollectionChanged(new List<TItem>(), new List<TItem>() { item });
            return true;
        }

        public virtual bool Remove(TItem itemToRemove)
        {
            return Remove(itemToRemove.Id);
        }

        public virtual bool Remove(IEnumerable<TItem> itemsToRemove)
        {
            if (itemsToRemove?.Any() != true)
            {
                return false;
            }

            var oldItems = itemsToRemove.ToList();
            lock (collectionLock)
            {
                foreach (var item in oldItems)
                {
                    if (Get(item.Id) == null)
                    {
                        throw new Exception($"Item {item.Id} doesn't exists.");
                    }

                    if (isPersistent)
                    {
                        WriteStorage(() => liteCollection.Delete(item.Id));
                    }

                    Items.TryRemove(item.Id, out _);
                }
            }

            OnCollectionChanged(new List<TItem>(), oldItems);
            return true;
        }

        public virtual void Update(TItem itemToUpdate)
        {
            ItemUpdateEvent<TItem> update;
            lock (collectionLock)
            {
                update = UpdateItem(itemToUpdate);
            }

            OnItemUpdated(new List<ItemUpdateEvent<TItem>>() { update });
        }

        public virtual void Update(IEnumerable<TItem> itemsToUpdate)
        {
            var updates = new List<ItemUpdateEvent<TItem>>();
            lock (collectionLock)
            {
                foreach (var item in itemsToUpdate)
                {
                    updates.Add(UpdateItem(item));
                }
            }

            if (updates.Count > 0)
            {
                OnItemUpdated(updates);
            }
        }

        private ItemUpdateEvent<TItem> UpdateItem(TItem item)
        {
            // Items are usually changed directly before this is called, so the storage is the only place with their old data.
            var oldData = GetOldItemData(item);
            if (isPersistent)
            {
                SaveItemData(item);
            }

            var loadedItem = Get(item.Id);
            if (!ReferenceEquals(loadedItem, item))
            {
                item.CopyDiffTo(loadedItem);
            }

            ForgetFieldName(loadedItem);
            return new ItemUpdateEvent<TItem>(oldData, loadedItem);
        }

        private TItem GetOldItemData(TItem item)
        {
            TItem oldData = null;
            if (isPersistent)
            {
                try
                {
                    oldData = GetItemData(item.Id);
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, "Failed to read stored item data.");
                }

                // This should never ever happen, but there are automatic crash reports of Playnite db files being corrupted.
                // This happens because of trash launchers from games like Zula,
                // which mess with Playnite process and dump their log entries to our files.
                // This will most likely cause some other issues, but at least it won't crash the whole app.
                if (oldData == null && Items.ContainsKey(item.Id))
                {
                    logger.Error($"Stored data of item {item.Id} are missing.");
                    oldData = Get(item.Id).GetClone();
                }
            }
            else
            {
                oldData = Get(item.Id);
            }

            if (oldData == null)
            {
                throw new Exception($"Item {item.Id} doesn't exists.");
            }

            return oldData;
        }

        public void Clear()
        {
            throw new NotSupportedException();
        }

        public bool Contains(TItem item)
        {
            return Items.ContainsKey(item.Id);
        }

        public void CopyTo(TItem[] array, int arrayIndex)
        {
            Items.Values.CopyTo(array, arrayIndex);
        }

        public IEnumerator<TItem> GetEnumerator()
        {
            return Items.Values.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return Items.Values.GetEnumerator();
        }

        internal void OnCollectionChanged(List<TItem> addedItems, List<TItem> removedItems)
        {
            if (!IsEventsEnabled)
            {
                return;
            }

            if (!isEventBufferEnabled)
            {
                ItemCollectionChanged?.Invoke(this, new ItemCollectionChangedEventArgs<TItem>(addedItems, removedItems));
            }
            else
            {
                AddedItemsEventBuffer.AddRange(addedItems);
                RemovedItemsEventBuffer.AddRange(removedItems);
            }
        }

        internal void OnItemUpdated(IEnumerable<ItemUpdateEvent<TItem>> updates)
        {
            if (!IsEventsEnabled)
            {
                return;
            }

            if (!isEventBufferEnabled)
            {
                ItemUpdated?.Invoke(this, new ItemUpdatedEventArgs<TItem>(updates));
            }
            else
            {
                foreach (var update in updates)
                {
                    if (ItemUpdatesEventBuffer.TryGetValue(update.NewData.Id, out var existing))
                    {
                        existing.NewData = update.NewData;
                    }
                    else
                    {
                        ItemUpdatesEventBuffer.Add(update.NewData.Id, update);
                    }
                }
            }
        }

        public void BeginBufferUpdate()
        {
            isEventBufferEnabled = true;
            bufferDepth++;
        }

        public void EndBufferUpdate()
        {
            // In case nested buffers are used then we end only when top level one clear.
            if (bufferDepth >= 1)
            {
                bufferDepth--;
            }

            if (bufferDepth == 0)
            {
                isEventBufferEnabled = false;
                if (AddedItemsEventBuffer.Count > 0 || RemovedItemsEventBuffer.Count > 0)
                {
                    OnCollectionChanged(AddedItemsEventBuffer.ToList(), RemovedItemsEventBuffer.ToList());
                    AddedItemsEventBuffer.Clear();
                    RemovedItemsEventBuffer.Clear();
                }

                if (ItemUpdatesEventBuffer.Count > 0)
                {
                    OnItemUpdated(ItemUpdatesEventBuffer.Values);
                    ItemUpdatesEventBuffer.Clear();
                }
            }
        }

        public IEnumerable<TItem> GetClone()
        {
            return this.Select(a => a.GetClone());
        }

        public IDisposable BufferedUpdate()
        {
            return new EventBufferHandler<TItem>(this);
        }
    }
}
