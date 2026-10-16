namespace BMSBT.Services
{
    public static class AuditDiffHelper
    {
        public static (Dictionary<string, object?> oldData, Dictionary<string, object?> newData) BuildDiff(
            IReadOnlyDictionary<string, object?> oldValues,
            IReadOnlyDictionary<string, object?> newValues)
        {
            var oldData = new Dictionary<string, object?>();
            var newData = new Dictionary<string, object?>();

            foreach (var key in oldValues.Keys.Union(newValues.Keys))
            {
                oldValues.TryGetValue(key, out var oldValue);
                newValues.TryGetValue(key, out var newValue);

                if (ValuesEqual(oldValue, newValue))
                {
                    continue;
                }

                oldData[key] = NormalizeForLog(oldValue);
                newData[key] = NormalizeForLog(newValue);
            }

            return (oldData, newData);
        }

        /// <summary>
        /// True when values are the same for audit purposes (null/empty/whitespace treated as equal for strings).
        /// </summary>
        public static bool ValuesEqual(object? left, object? right)
        {
            if ((left is null || left is string) && (right is null || right is string))
            {
                var ls = NormalizeString(left as string);
                var rs = NormalizeString(right as string);
                return string.Equals(ls, rs, StringComparison.Ordinal);
            }

            return Equals(left, right);
        }

        private static string? NormalizeString(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static object? NormalizeForLog(object? value)
        {
            if (value is string s)
                return NormalizeString(s);
            return value;
        }
    }
}
