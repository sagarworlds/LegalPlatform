using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Core infrastructure containers
var rabbitmq = builder.AddRabbitMQ("rabbitmq");
var postgres = builder.AddPostgres("postgres")
    .WithPgAdmin();

string GetConfigOrDevDefault(string key, string devDefault)
{
    var value = builder.Configuration[key];
    if (!string.IsNullOrWhiteSpace(value))
    {
        return value;
    }

    if (builder.Environment.IsDevelopment())
    {
        return devDefault;
    }

    throw new InvalidOperationException($"Missing required configuration '{key}' outside Development.");
}

// Local-only container credentials in Development; non-Development must provide configuration.
var minioAccessKey = GetConfigOrDevDefault("Storage:AccessKey", "minioadmin");
var minioSecretKey = GetConfigOrDevDefault("Storage:SecretKey", "minioadmin");
var elasticUsername = GetConfigOrDevDefault("Elasticsearch:Username", "elastic");
var elasticPassword = GetConfigOrDevDefault("Elasticsearch:Password", "devpassword123");
var jwtSigningKey = GetConfigOrDevDefault("JwtSettings:Secret", "local_dev_signing_key_do_not_use_outside_development_32+");

// MinIO S3 Object Storage container defined as a generic container
var minio = builder.AddContainer("minio", "minio/minio")
    .WithImageTag("latest")
    .WithArgs("server", "/data", "--console-address", ":9001")
    .WithHttpEndpoint(targetPort: 9000, port: 9000, name: "api")
    .WithHttpEndpoint(targetPort: 9001, port: 9001, name: "console")
    .WithHttpHealthCheck("/minio/health/live", endpointName: "api")
    .WithEnvironment("MINIO_ROOT_USER", minioAccessKey)
    .WithEnvironment("MINIO_ROOT_PASSWORD", minioSecretKey);

// Mailpit SMTP container
var mailpit = builder.AddContainer("mailpit", "axllent/mailpit")
    .WithImageTag("latest")
    .WithHttpEndpoint(targetPort: 8025, port: 8025, name: "web")
    .WithHttpEndpoint(targetPort: 1025, port: 1025, name: "smtp")
    .WithHttpHealthCheck("/livez", endpointName: "web");

// Elasticsearch container with basic security enabled
var elasticsearch = builder.AddContainer("elasticsearch", "docker.elastic.co/elasticsearch/elasticsearch")
    .WithImageTag("8.11.1")
    .WithHttpEndpoint(targetPort: 9200, port: 9200, name: "http")
    .WithHttpHealthCheck("/_cluster/health", endpointName: "http")
    .WithEnvironment("discovery.type", "single-node")
    .WithEnvironment("xpack.security.enabled", "true")
    .WithEnvironment("ELASTIC_PASSWORD", elasticPassword);

// Individual PostgreSQL databases per microservice
var identityDb = postgres.AddDatabase("identity-db", "identity_db");
var userDb = postgres.AddDatabase("user-db", "user_db");
var organizationDb = postgres.AddDatabase("organization-db", "organization_db");
var documentDb = postgres.AddDatabase("document-db", "document_db");
var caseDb = postgres.AddDatabase("case-db", "case_db");
var workflowDb = postgres.AddDatabase("workflow-db", "workflow_db");
var notificationDb = postgres.AddDatabase("notification-db", "notification_db");
var reportingDb = postgres.AddDatabase("reporting-db", "reporting_db");
var auditDb = postgres.AddDatabase("audit-db", "audit_db");

// Service Declarations
var identityService = builder.AddProject<Projects.IdentityService>("identityservice")
    .WithReference(identityDb)
    .WaitFor(identityDb)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var userService = builder.AddProject<Projects.UserService>("userservice")
    .WithReference(userDb)
    .WaitFor(userDb)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var organizationService = builder.AddProject<Projects.OrganizationService>("organizationservice")
    .WithReference(organizationDb)
    .WaitFor(organizationDb)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var documentService = builder.AddProject<Projects.DocumentService>("documentservice")
    .WithReference(documentDb)
    .WaitFor(documentDb)
    .WithEnvironment("ConnectionStrings__minio", minio.GetEndpoint("api"))
    .WithEnvironment("Storage__AccessKey", minioAccessKey)
    .WithEnvironment("Storage__SecretKey", minioSecretKey)
    .WaitFor(minio)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var caseService = builder.AddProject<Projects.CaseService>("caseservice")
    .WithReference(caseDb)
    .WaitFor(caseDb)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var workflowService = builder.AddProject<Projects.WorkflowService>("workflowservice")
    .WithReference(workflowDb)
    .WaitFor(workflowDb)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var notificationService = builder.AddProject<Projects.NotificationService>("notificationservice")
    .WithReference(notificationDb)
    .WaitFor(notificationDb)
    .WithEnvironment("Smtp__Host", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Host))
    .WithEnvironment("Smtp__Port", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Port))
    .WaitFor(mailpit)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var searchService = builder.AddProject<Projects.SearchService>("searchservice")
    .WithEnvironment("ConnectionStrings__elasticsearch", elasticsearch.GetEndpoint("http"))
    .WithEnvironment("Elasticsearch__Username", elasticUsername)
    .WithEnvironment("Elasticsearch__Password", elasticPassword)
    .WaitFor(elasticsearch)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var reportingService = builder.AddProject<Projects.ReportingService>("reportingservice")
    .WithReference(reportingDb)
    .WaitFor(reportingDb)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

var auditService = builder.AddProject<Projects.AuditService>("auditservice")
    .WithReference(auditDb)
    .WaitFor(auditDb)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

// Every service that issues or validates a token needs the same signing key. The Gateway only
// proxies requests, so it is deliberately excluded.
IResourceBuilder<ProjectResource>[] tokenAwareServices =
[
    identityService, userService, organizationService, documentService, caseService,
    workflowService, notificationService, searchService, reportingService, auditService
];

foreach (var service in tokenAwareServices)
{
    service.WithEnvironment("JwtSettings__Secret", jwtSigningKey);
}

// Gateway (YARP Reverse Proxy)
builder.AddProject<Projects.Gateway>("gateway")
    .WithReference(identityService)
    .WithReference(userService)
    .WithReference(organizationService)
    .WithReference(documentService)
    .WithReference(caseService)
    .WithReference(workflowService)
    .WithReference(notificationService)
    .WithReference(searchService)
    .WithReference(reportingService)
    .WithReference(auditService)
    .WithExternalHttpEndpoints();

builder.Build().Run();
