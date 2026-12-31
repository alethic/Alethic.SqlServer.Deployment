using System;
using System.Collections.Generic;
using System.Linq;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Describes a SQL Server Agent job.
    /// </summary>
    public class SqlDeploymentJob
    {

        /// <summary>
        /// Gets or sets the name of the job, which it is found by.
        /// </summary>
        public SqlDeploymentExpression? Name { get; set; }

        /// <summary>
        /// Gets or sets the description of the job. When absent an existing description is left alone.
        /// </summary>
        public SqlDeploymentExpression? Description { get; set; }

        /// <summary>
        /// Gets or sets the login that owns the job, which its T-SQL steps run as. When absent the owner
        /// is left alone, and a new job belongs to the login that deploys it.
        /// </summary>
        public SqlDeploymentExpression? Owner { get; set; }

        /// <summary>
        /// Gets or sets whether the job is enabled. The default is <c>true</c>.
        /// </summary>
        public SqlDeploymentExpression? Enabled { get; set; }

        /// <summary>
        /// Gets the steps of the job, in order.
        /// </summary>
        public IList<SqlDeploymentJobStep> Steps { get; } = new List<SqlDeploymentJobStep>();

        /// <summary>
        /// Gets the schedules of the job.
        /// </summary>
        public ICollection<SqlDeploymentJobSchedule> Schedules { get; } = new List<SqlDeploymentJobSchedule>();

        /// <summary>
        /// Generates the step required to ensure the job.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="category"></param>
        /// <returns></returns>
        internal SqlDeploymentJobAction Compile(SqlDeploymentCompileContext context, string category)
        {
            var name = Name?.Expand(context);
            if (string.IsNullOrEmpty(name))
                throw new SqlDeploymentException($"A job in category '{category}' has no Name.");
            if (Steps.Count == 0)
                throw new SqlDeploymentException($"Job '{name}' has no Step.");

            var steps = Steps.Select((step, i) => step.Compile(context, name, i == Steps.Count - 1)).ToList();
            var schedules = Schedules.Select(i => i.Compile(context, name)).ToList();

            var duplicate = schedules.GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(i => i.Count() > 1);
            if (duplicate != null)
                throw new SqlDeploymentException($"Job '{name}' has more than one schedule named '{duplicate.Key}'.");

            return new SqlDeploymentJobAction(
                context.Instance,
                name,
                category,
                NullIfEmpty(Description?.Expand(context)),
                NullIfEmpty(Owner?.Expand(context)),
                ExpandBoolean(Enabled, context, true),
                steps,
                schedules);
        }

        /// <summary>
        /// Returns <c>null</c> for an empty string: an empty expansion means unset.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        internal static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>
        /// Expands a boolean, or returns the default when it is absent or empty.
        /// </summary>
        /// <param name="expression"></param>
        /// <param name="context"></param>
        /// <param name="defaultValue"></param>
        /// <returns></returns>
        internal static bool ExpandBoolean(SqlDeploymentExpression? expression, SqlDeploymentCompileContext context, bool defaultValue)
        {
            var value = expression?.Expand(context);
            if (string.IsNullOrEmpty(value))
                return defaultValue;

            return bool.TryParse(value, out var b) ? b : throw new SqlDeploymentException($"'{value}' is not 'true' or 'false'.");
        }

    }

}
