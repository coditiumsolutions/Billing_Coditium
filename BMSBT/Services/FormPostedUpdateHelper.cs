using System.Reflection;
using Microsoft.AspNetCore.Http;

namespace BMSBT.Services
{
    /// <summary>
    /// Copies values from a posted model onto an existing entity only for properties
    /// that were present in the form. Prevents unbound fields from being wiped to null
    /// and incorrectly appearing in audit logs.
    /// </summary>
    public static class FormPostedUpdateHelper
    {
        private static readonly HashSet<string> SkipProperties = new(StringComparer.OrdinalIgnoreCase)
        {
            "Uid",
            "Id",
            "PasswordHash"
        };

        public static void ApplyPostedProperties<T>(T target, T source, IFormCollection form, params string[] additionalSkip)
            where T : class
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(form);

            var formKeys = new HashSet<string>(form.Keys, StringComparer.OrdinalIgnoreCase);
            var skip = new HashSet<string>(SkipProperties, StringComparer.OrdinalIgnoreCase);
            if (additionalSkip is { Length: > 0 })
            {
                foreach (var name in additionalSkip)
                {
                    if (!string.IsNullOrWhiteSpace(name))
                        skip.Add(name.Trim());
                }
            }

            foreach (var prop in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite)
                    continue;

                if (prop.GetIndexParameters().Length > 0)
                    continue;

                if (skip.Contains(prop.Name))
                    continue;

                if (!formKeys.Contains(prop.Name))
                    continue;

                prop.SetValue(target, prop.GetValue(source));
            }
        }
    }
}
