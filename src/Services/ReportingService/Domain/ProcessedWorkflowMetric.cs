using System;
using SharedKernel.Domain;

namespace ReportingService.Domain;

public class ProcessedWorkflowMetric : Entity<Guid>
{
    public Guid WorkflowInstanceId { get; set; }
    public string MetricName { get; set; } = string.Empty;
    public Guid TenantId { get; set; }
    public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;

    public ProcessedWorkflowMetric(Guid id, Guid workflowInstanceId, string metricName, Guid tenantId) : base(id)
    {
        WorkflowInstanceId = workflowInstanceId;
        MetricName = metricName;
        TenantId = tenantId;
        ProcessedAt = DateTime.UtcNow;
    }

#pragma warning disable CS8618
    protected ProcessedWorkflowMetric() { }
#pragma warning restore CS8618
}
