using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Alethic.SqlServer.Deployment.Internal;

using Microsoft.Extensions.Logging;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Removes the SQL Server Agent jobs of a category that are not among those named.
    /// </summary>
    public class SqlDeploymentJobCategoryAction : SqlDeploymentAction
    {

        /// <summary>
        /// Initializes a new instance.
        /// </summary>
        /// <param name="instance"></param>
        /// <param name="category"></param>
        /// <param name="jobs"></param>
        public SqlDeploymentJobCategoryAction(SqlInstance instance, string category, IEnumerable<string> jobs) :
            base(instance)
        {
            if (string.IsNullOrEmpty(category))
                throw new ArgumentException("A job category needs a name.", nameof(category));
            if (jobs == null)
                throw new ArgumentNullException(nameof(jobs));

            Category = category;
            Jobs = jobs.ToList();
        }

        /// <summary>
        /// Gets the name of the category.
        /// </summary>
        public string Category { get; }

        /// <summary>
        /// Gets the names of the jobs that stay.
        /// </summary>
        public IReadOnlyList<string> Jobs { get; }

        /// <inheritdoc />
        public override bool SupportsDryRun => true;

        /// <summary>
        /// Applies the step to the instance.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public override async Task ExecuteAsync(SqlDeploymentExecuteContext context, CancellationToken cancellationToken = default)
        {
            using var cnn = await OpenConnectionAsync(cancellationToken);

            if (await SqlAgentJobs.IsBuiltInCategoryAsync(cnn, Category, cancellationToken))
            {
                SqlAgentJobs.Fail(context, $"Job category '{Category}' is SQL Server's own; the jobs in it are left as they are.");
                return;
            }

            var t = await cnn.LoadDataTableAsync($@"
                SELECT      j.job_id,
                            j.name
                FROM        msdb.dbo.sysjobs j
                INNER JOIN  msdb.dbo.syscategories c
                    ON      c.category_id = j.category_id
                WHERE       c.category_class = 1
                    AND     c.name = {Category}
                ORDER BY    j.name", cancellationToken: cancellationToken);

            foreach (DataRow row in t.Rows)
                if (Jobs.Contains((string)row["name"], StringComparer.OrdinalIgnoreCase) == false)
                    await SqlAgentJobs.RemoveAsync(context, cnn, (Guid)row["job_id"], (string)row["name"], cancellationToken);
        }

    }

}
