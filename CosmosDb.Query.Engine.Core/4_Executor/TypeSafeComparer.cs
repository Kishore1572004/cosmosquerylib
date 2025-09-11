using System;
using System.Globalization;

namespace CosmosDb.Query.Engine.Executor
{
    /// <summary>
    /// Provides robust, type-aware comparison for any two objects, prioritizing
    /// direct numeric conversion over string parsing.
    /// </summary>
    internal static class TypeSafeComparer
    {
        public static int Compare(object left, object right)
        {
            if (left == null && right == null) return 0;
            if (left == null) return -1; // SQL standard: NULLs are smallest
            if (right == null) return 1;

            // Priority 1: Direct Numeric Comparison (handles long, int, double, etc.)
            if (IsNumeric(left) && IsNumeric(right))
            {
                try
                {
                    return Convert.ToDecimal(left).CompareTo(Convert.ToDecimal(right));
                }
                catch
                {
                    // Fallback in case of a very large number that decimal can't handle.
                }
            }

            // Priority 2: String-to-Number Comparison (handles "300" > 200)
            if (decimal.TryParse(left.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var decLeft) &&
                decimal.TryParse(right.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var decRight))
            {
                return decLeft.CompareTo(decRight);
            }

            // Priority 3: DateTime Comparison
            if (DateTime.TryParse(left.ToString(), null, DateTimeStyles.AdjustToUniversal, out var dtLeft) &&
                DateTime.TryParse(right.ToString(), null, DateTimeStyles.AdjustToUniversal, out var dtRight))
            {
                return dtLeft.CompareTo(dtRight);
            }

            // Priority 4: Last resort, simple string comparison.
            return string.Compare(left.ToString(), right.ToString(), StringComparison.Ordinal);
        }

        public static bool Equals(object left, object right)
        {
            if (left == null && right == null) return true;
            if (left == null || right == null) return false;

            if (IsNumeric(left) && IsNumeric(right))
            {
                try { return Convert.ToDecimal(left) == Convert.ToDecimal(right); } catch { /* fallback */ }
            }

            if (decimal.TryParse(left.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var decLeft) &&
                decimal.TryParse(right.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var decRight))
            {
                return decLeft == decRight;
            }

            if (bool.TryParse(left.ToString(), out var boolLeft) && bool.TryParse(right.ToString(), out var boolRight))
            {
                return boolLeft == boolRight;
            }

            return string.Equals(left.ToString(), right.ToString(), StringComparison.Ordinal);
        }

        private static bool IsNumeric(object value)
        {
            return value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal;
        }
    }
}