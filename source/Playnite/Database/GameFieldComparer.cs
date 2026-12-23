using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Playnite.Database
{
    public class GameFieldComparer : IEqualityComparer<string>
    {
        public static readonly GameFieldComparer Instance = new GameFieldComparer();

        public bool Equals(string x, string y)
        {
            return StringEquals(x, y);
        }

        public static bool StringEquals(string x, string y)
        {
            if (x.IsNullOrEmpty() && y.IsNullOrEmpty())
            {
                return true;
            }

            if (!x.IsNullOrEmpty() && y.IsNullOrEmpty())
            {
                return false;
            }

            if (x.IsNullOrEmpty() && !y.IsNullOrEmpty())
            {
                return false;
            }

            return string.Equals(Normalize(x), Normalize(y), StringComparison.InvariantCultureIgnoreCase);
        }

        /// <summary>
        /// Removes characters that are ignored when comparing field names (white space and dashes).
        /// </summary>
        internal static string Normalize(string name)
        {
            StringBuilder result = null;
            for (int i = 0; i < name.Length; i++)
            {
                var ignored = name[i] == '-' || char.IsWhiteSpace(name[i]);
                if (ignored && result == null)
                {
                    result = new StringBuilder(name, 0, i, name.Length);
                }
                else if (!ignored)
                {
                    result?.Append(name[i]);
                }
            }

            return result?.ToString() ?? name;
        }

        public static bool FieldEquals<T>(T x, string y) where T : DatabaseObject
        {
            return StringEquals(x.Name, y);
        }

        public static bool FieldEquals<T>(T x, T y) where T : DatabaseObject
        {
            return StringEquals(x.Name, y.Name);
        }

        public int GetHashCode(string obj)
        {
            return Normalize(obj).ToLower().GetHashCode();
        }
    }
}
