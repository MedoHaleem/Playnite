using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;

namespace Playnite
{
    /// <summary>
    /// Sorts view entries the same way WPF does for the equivalent SortDescriptions, but without reading
    /// properties via reflection and running culture comparison on every single comparison.
    /// Sort values are calculated once per entry and stay the same until the entry goes through view's filter again.
    /// </summary>
    public class GamesCollectionViewEntryComparer : IComparer
    {
        internal class SortValue
        {
            // False if the value has to be compared against current entry data before it's used again.
            public bool IsCurrent;
            public object Value;
            // Database objects without a name and empty lists go after everything else.
            public bool IsEmpty;
            // Sort key for textual values, null for everything else.
            public byte[] SortKey;
            // What the sort key was generated from.
            public string Text;
            public CompareInfo CompareInfo;
        }

        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly ConcurrentDictionary<string, Func<GamesCollectionViewEntry, object>> getters =
            new ConcurrentDictionary<string, Func<GamesCollectionViewEntry, object>>();

        private readonly Func<GamesCollectionViewEntry, object>[] fields;
        private readonly bool[] descending;

        public GamesCollectionViewEntryComparer(IList<SortDescription> sortDescriptions)
        {
            fields = sortDescriptions.Select(a => getters.GetOrAdd(a.PropertyName, CreateGetter)).ToArray();
            descending = sortDescriptions.Select(a => a.Direction == ListSortDirection.Descending).ToArray();
        }

        public int Compare(object x, object y)
        {
            if (ReferenceEquals(x, y) || !(x is GamesCollectionViewEntry entryX) || !(y is GamesCollectionViewEntry entryY))
            {
                return 0;
            }

            var valuesX = entryX.GetSortValues(this, fields.Length);
            var valuesY = entryY.GetSortValues(this, fields.Length);
            for (int i = 0; i < fields.Length; i++)
            {
                var result = CompareValues(GetValue(valuesX, i, entryX), GetValue(valuesY, i, entryY));
                if (result != 0)
                {
                    return descending[i] ? -result : result;
                }
            }

            return 0;
        }

        private static Func<GamesCollectionViewEntry, object> CreateGetter(string propertyName)
        {
            var entry = Expression.Parameter(typeof(GamesCollectionViewEntry));
            return Expression.Lambda<Func<GamesCollectionViewEntry, object>>(
                Expression.Convert(Expression.Property(entry, propertyName), typeof(object)), entry).Compile();
        }

        private SortValue GetValue(SortValue[] values, int index, GamesCollectionViewEntry entry)
        {
            var value = values[index] ?? (values[index] = new SortValue());
            if (!value.IsCurrent)
            {
                UpdateValue(value, GetFieldValue(index, entry));
                value.IsCurrent = true;
            }

            return value;
        }

        // SortDescriptions treat values that failed to load as null. Exception thrown from here would fail the whole view refresh.
        private object GetFieldValue(int index, GamesCollectionViewEntry entry)
        {
            try
            {
                return fields[index](entry);
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to get sort value.");
                return null;
            }
        }

        // Cultures and options have to match what the original comparison of each type uses:
        // CollectionView compares strings using invariant culture, DatabaseObject and ComparableDbItemList use current one.
        private static void UpdateValue(SortValue sortValue, object value)
        {
            sortValue.Value = null;
            sortValue.IsEmpty = false;
            switch (value)
            {
                case string text:
                    SetText(sortValue, text, CultureInfo.InvariantCulture, CompareOptions.None);
                    break;
                case DatabaseObject dbObject:
                    SetText(sortValue, dbObject.Name, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
                    sortValue.IsEmpty = string.IsNullOrEmpty(dbObject.Name);
                    break;
                case IEnumerable list:
                    var items = list.Cast<object>().ToList();
                    SetText(sortValue, items.Count == 0 ? null : string.Join(", ", items), CultureInfo.CurrentCulture, CompareOptions.None);
                    sortValue.IsEmpty = items.Count == 0;
                    break;
                default:
                    SetText(sortValue, null, null, CompareOptions.None);
                    sortValue.Value = value is Enum ? Convert.ToInt64(value) : value;
                    break;
            }
        }

        private static void SetText(SortValue sortValue, string text, CultureInfo culture, CompareOptions options)
        {
            if (text == null)
            {
                sortValue.Text = null;
                sortValue.SortKey = null;
            }
            // Generating sort keys is the expensive part and texts rarely change between refreshes.
            // Options don't have to be checked because they are always the same for a specific field.
            else if (sortValue.SortKey == null || sortValue.CompareInfo != culture.CompareInfo || !string.Equals(sortValue.Text, text, StringComparison.Ordinal))
            {
                sortValue.Text = text;
                sortValue.CompareInfo = culture.CompareInfo;
                sortValue.SortKey = culture.CompareInfo.GetSortKey(text, options).KeyData;
            }
        }

        private static int CompareValues(SortValue x, SortValue y)
        {
            if (x.IsEmpty || y.IsEmpty)
            {
                return x.IsEmpty.CompareTo(y.IsEmpty);
            }

            if (x.SortKey != null && y.SortKey != null)
            {
                return CompareSortKeys(x.SortKey, y.SortKey);
            }

            if (x.SortKey != null || y.SortKey != null)
            {
                // The other one is null, which always goes first.
                return x.SortKey == null ? -1 : 1;
            }

            return Comparer.DefaultInvariant.Compare(x.Value, y.Value);
        }

        private static int CompareSortKeys(byte[] x, byte[] y)
        {
            var length = Math.Min(x.Length, y.Length);
            for (int i = 0; i < length; i++)
            {
                if (x[i] != y[i])
                {
                    return x[i] < y[i] ? -1 : 1;
                }
            }

            return x.Length.CompareTo(y.Length);
        }
    }
}
