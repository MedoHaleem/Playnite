using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Playnite
{
    /// <summary>
    /// Replaces a long list of merged dictionaries with a single one that knows which of them has the value.
    ///
    /// WPF looks up a resource by asking every merged dictionary, last one first, and each of them takes a lock.
    /// Themes consist of more than hundred dictionaries and every element on a screen needs several lookups,
    /// most of them for things that are not in any dictionary (styles for basic elements like Border or Grid).
    /// That used to be the most expensive part of scrolling the library.
    /// </summary>
    public class ResourceIndex : ResourceDictionary
    {
        private sealed class Reference
        {
            public readonly ResourceDictionary Dictionary;

            public Reference(ResourceDictionary dictionary)
            {
                Dictionary = dictionary;
            }
        }

        // Add-ons can go through merged dictionaries and not all of them expect one without a source.
        internal static readonly Uri EmptySource = new Uri("/Playnite;component/EmptyResources.xaml", UriKind.Relative);

        private readonly ResourceDictionary[] dictionaries;

        private ResourceIndex(IEnumerable<ResourceDictionary> dictionaries)
        {
            Source = EmptySource;
            this.dictionaries = dictionaries.ToArray();

            var references = new Dictionary<object, Reference>();
            foreach (var dictionary in this.dictionaries)
            {
                var reference = new Reference(dictionary);
                foreach (var key in GetAllKeys(dictionary))
                {
                    references[key] = reference;
                }
            }

            foreach (var reference in references)
            {
                Add(reference.Key, reference.Value);
            }
        }

        /// <summary>
        /// Moves all currently merged dictionaries to an index.
        /// Dictionaries that are merged later work as usual and have priority over the indexed ones.
        /// Keys that are added to indexed dictionaries after this are not going to be found, changed values are.
        /// </summary>
        public static void Apply(ResourceDictionary resources)
        {
            var merged = resources.MergedDictionaries;
            var count = merged.Count;
            if (count == 0)
            {
                return;
            }

            // The index goes in first so that resources are available the whole time.
            merged.Add(new ResourceIndex(merged.Where(a => a != null)));
            for (int i = 0; i < count; i++)
            {
                merged.RemoveAt(0);
            }
        }

        private static IEnumerable<object> GetAllKeys(ResourceDictionary dictionary)
        {
            return dictionary.MergedDictionaries.Where(a => a != null).SelectMany(GetAllKeys).Concat(dictionary.Keys.Cast<object>());
        }

        protected override void OnGettingValue(object key, ref object value, out bool canCache)
        {
            if (!(value is Reference reference))
            {
                base.OnGettingValue(key, ref value, out canCache);
                return;
            }

            // The original dictionary does its own caching. It also has to stay in control of values
            // that are not supposed to be shared and of those that get replaced later.
            canCache = false;
            value = reference.Dictionary[key];
            if (value == null)
            {
                // A resource that is just being created doesn't find itself, which is how styles that are based on
                // a style with the same key get to the one from a dictionary with lower priority.
                for (int i = dictionaries.Length - 1; i >= 0 && value == null; i--)
                {
                    value = dictionaries[i][key];
                }
            }
        }
    }
}
