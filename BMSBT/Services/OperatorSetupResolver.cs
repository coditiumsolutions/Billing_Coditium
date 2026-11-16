using BMSBT.Models;
using Microsoft.EntityFrameworkCore;

namespace BMSBT.Services
{
    /// <summary>
    /// Resolves OperatorsSetup for the logged-in user.
    /// Prefers OperatorName = username so billing month matches Operator Setup UI,
    /// then falls back to OperatorID (session / EmployeeId).
    /// </summary>
    public static class OperatorSetupResolver
    {
        /// <summary>
        /// OperatorsSetup row where OperatorName equals the logged-in username (case-insensitive).
        /// </summary>
        public static OperatorsSetup? ResolveByOperatorName(BmsbtContext db, string? userName)
        {
            if (string.IsNullOrWhiteSpace(userName))
                return null;

            var name = userName.Trim();
            return db.OperatorsSetups
                .AsEnumerable()
                .FirstOrDefault(o => string.Equals(o.OperatorName?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        public static bool HasRecordForUser(BmsbtContext db, string? userName) =>
            ResolveByOperatorName(db, userName) != null;

        public static OperatorsSetup? Resolve(BmsbtContext db, string? userName, string? operatorId)
        {
            var byName = ResolveByOperatorName(db, userName);
            if (byName != null)
            {
                return byName;
            }

            if (!string.IsNullOrWhiteSpace(operatorId))
            {
                var oid = operatorId.Trim();
                return db.OperatorsSetups
                    .AsEnumerable()
                    .FirstOrDefault(o => string.Equals(o.OperatorID?.Trim(), oid, StringComparison.OrdinalIgnoreCase));
            }

            return null;
        }
    }
}
