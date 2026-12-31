using System;
using System.Collections.Generic;
using System.Linq;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Ensures the SQL Server Agent jobs of a category exist as described, and can drop those in the
    /// category that are not described.
    /// </summary>
    public class SqlDeploymentJobs
    {

        /// <summary>
        /// Gets or sets the name of the job category the jobs are kept in, created when missing. When
        /// the expression expands to an empty string nothing is compiled, so a manifest can leave jobs
        /// alone wherever a parameter is not set.
        /// </summary>
        public SqlDeploymentExpression? Category { get; set; }

        /// <summary>
        /// Gets or sets whether a job found in the category that is not among <see cref="Jobs"/> is dropped.
        /// The default is <c>false</c>.
        /// </summary>
        public SqlDeploymentExpression? DropJobsNotInSource { get; set; }

        /// <summary>
        /// Gets the jobs of the category.
        /// </summary>
        public ICollection<SqlDeploymentJob> Jobs { get; } = new List<SqlDeploymentJob>();

        /// <summary>
        /// Generates the steps required to ensure the jobs.
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        public IEnumerable<SqlDeploymentAction> Compile(SqlDeploymentCompileContext context)
        {
            // a category left out is a mistake; one that expands to nothing was turned off
            if (Category == null)
                throw new SqlDeploymentException("Jobs has no Category.");

            var category = Category.Value.Expand(context);
            if (string.IsNullOrEmpty(category))
                yield break;

            var actions = Jobs.Select(i => i.Compile(context, category)).ToList();

            var duplicate = actions.GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(i => i.Count() > 1);
            if (duplicate != null)
                throw new SqlDeploymentException($"Job '{duplicate.Key}' is described more than once in category '{category}'.");

            foreach (var action in actions)
                yield return action;

            // after the jobs, so what replaces a job is in place first
            if (SqlDeploymentJob.ExpandBoolean(DropJobsNotInSource, context, false))
                yield return new SqlDeploymentJobCategoryAction(context.Instance, category, actions.Select(i => i.Name));
        }

    }

}
