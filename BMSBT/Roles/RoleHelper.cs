using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace BMSBT.Roles
{
    public static class RoleHelper
    {
        public static IReadOnlyList<string> ParseRoles(string? roleString)
        {
            if (string.IsNullOrWhiteSpace(roleString))
            {
                return Array.Empty<string>();
            }

            return roleString
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
        }

        public static IReadOnlyList<string> GetRolesFromClaims(ClaimsPrincipal user)
        {
            var roleClaim = user.Claims.FirstOrDefault(c => c.Type == ClaimTypes.Role)?.Value;
            return ParseRoles(roleClaim);
        }

        public static bool HasAnyRole(IEnumerable<string> userRoles, params string[] requiredRoles)
        {
            var roles = userRoles.ToList();
            return requiredRoles.Any(required =>
                roles.Contains(required, StringComparer.OrdinalIgnoreCase));
        }

        public static bool CanAccessAuditModule(IEnumerable<string> userRoles)
            => HasAnyRole(userRoles, "Audit");

        /// <summary>All Modules sidebar "Audit Logs" link and Audit/AuditLogs page — Software role only.</summary>
        public static bool CanAccessAuditLogs(IEnumerable<string> userRoles)
            => HasAnyRole(userRoles, "Software");

        /// <summary>All Modules Configs link and Configs setup UI — Software role only.</summary>
        public static bool CanAccessSoftwareSetup(IEnumerable<string> userRoles)
            => HasAnyRole(userRoles, "Software");

        /// <summary>UsersManagement EditUser — only the Software role.</summary>
        public static bool CanEditUsers(IEnumerable<string> userRoles)
            => HasAnyRole(userRoles, "Software");

        public static IReadOnlyList<string> GetRolesFromHttpContext(HttpContext httpContext)
        {
            var fromClaims = GetRolesFromClaims(httpContext.User);
            if (fromClaims.Count > 0)
                return fromClaims;

            return ParseRoles(httpContext.Session.GetString("Role"));
        }
    }
}
