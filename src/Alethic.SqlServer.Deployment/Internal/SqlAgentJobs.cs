using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Alethic.SqlServer.Deployment.Internal
{

    /// <summary>
    /// What the steps that work on SQL Server Agent jobs share.
    /// </summary>
    static class SqlAgentJobs
    {

        /// <summary>
        /// Returns <c>true</c> if the job category is one SQL Server comes with, whose IDs are below 100.
        /// </summary>
        /// <param name="cnn"></param>
        /// <param name="category"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public static async Task<bool> IsBuiltInCategoryAsync(SqlConnection cnn, string category, CancellationToken cancellationToken)
        {
            return await cnn.ExecuteScalarAsync($"SELECT category_id FROM msdb.dbo.syscategories WHERE category_class = 1 AND name = {category}", cancellationToken: cancellationToken) is int and < 100;
        }

        /// <summary>
        /// Removes a job, with its history and the schedules no other job uses. A maintenance plan's job
        /// is removed along with the subplan it runs, which would otherwise keep it.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="cnn"></param>
        /// <param name="jobId"></param>
        /// <param name="name"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        public static async Task RemoveAsync(SqlDeploymentExecuteContext context, SqlConnection cnn, Guid jobId, string name, CancellationToken cancellationToken)
        {
            if (context.DryRun)
            {
                context.Logger.LogInformation("Dry run: would remove job {Name}.", name);
                return;
            }

            await cnn.ExecuteNonQueryAsync($@"
                DECLARE @subplan_id uniqueidentifier = (SELECT TOP (1) subplan_id FROM msdb.dbo.sysmaintplan_subplans WHERE job_id = {jobId});
                IF @subplan_id IS NOT NULL
                    EXEC msdb.dbo.sp_maintplan_delete_subplan @subplan_id = @subplan_id;
                IF EXISTS (SELECT * FROM msdb.dbo.sysjobs WHERE job_id = {jobId})
                    EXEC msdb.dbo.sp_delete_job @job_id = {jobId}, @delete_unused_schedule = 1;", cancellationToken: cancellationToken);

            context.Logger.LogInformation("Removed job {Name}.", name);
        }

        /// <summary>
        /// Stops the deployment over something that cannot be brought into line; a dry run reports it and
        /// carries on, so the rest of the plan is still reported.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="message"></param>
        public static void Fail(SqlDeploymentExecuteContext context, string message)
        {
            if (context.DryRun)
                context.Logger.LogWarning("Dry run: a deployment would fail here: {Message}", message);
            else
                throw new SqlDeploymentException(message);
        }

    }

}
