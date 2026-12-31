using System.Collections.Generic;

namespace Alethic.SqlServer.Deployment
{

    /// <summary>
    /// Ensures a SQL Server Agent job does not exist, whatever its category.
    /// </summary>
    public class SqlDeploymentRemovedJob
    {

        /// <summary>
        /// Gets or sets the name of the job. When absent or empty nothing is compiled.
        /// </summary>
        public SqlDeploymentExpression? Name { get; set; }

        /// <summary>
        /// Generates the steps required to remove the job.
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        public IEnumerable<SqlDeploymentAction> Compile(SqlDeploymentCompileContext context)
        {
            var name = Name?.Expand(context);
            if (string.IsNullOrEmpty(name))
                yield break;

            yield return new SqlDeploymentRemoveJobAction(context.Instance, name);
        }

    }

}
