using System;
using System.Threading;
using System.Threading.Tasks;

using Alethic.SqlServer.Deployment.Internal;

using Microsoft.Extensions.Logging;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Removes a SQL Server Agent job, if it exists.
    /// </summary>
    public class SqlDeploymentRemoveJobAction : SqlDeploymentAction
    {

        /// <summary>
        /// Initializes a new instance.
        /// </summary>
        /// <param name="instance"></param>
        /// <param name="name"></param>
        public SqlDeploymentRemoveJobAction(SqlInstance instance, string name) :
            base(instance)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A job needs a name.", nameof(name));

            Name = name;
        }

        /// <summary>
        /// Gets the name of the job.
        /// </summary>
        public string Name { get; }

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

            if (await cnn.ExecuteScalarAsync($"SELECT job_id FROM msdb.dbo.sysjobs WHERE name = {Name} AND originating_server_id = 0", cancellationToken: cancellationToken) is Guid jobId)
                await SqlAgentJobs.RemoveAsync(context, cnn, jobId, Name, cancellationToken);
            else
                context.Logger.LogInformation("Job {Name} does not exist.", Name);
        }

    }

}
