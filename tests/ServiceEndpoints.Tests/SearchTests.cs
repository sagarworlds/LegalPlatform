using Contracts;
using Elastic.Clients.Elasticsearch;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SearchService.Consumers;
using SearchService.Domain;
using SearchService.Endpoints;
using SearchService.Indexing;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

public class ElasticSearchIndexTests : IAsyncLifetime
{
    private FakeElasticsearch _elastic = null!;
    private ElasticSearchIndex _index = null!;

    public async Task InitializeAsync()
    {
        _elastic = await FakeElasticsearch.StartAsync();
        _index = new ElasticSearchIndex(new ElasticsearchClient(new ElasticsearchClientSettings(_elastic.Address)));
    }

    public async Task DisposeAsync() => await _elastic.DisposeAsync();

    private static SearchItem NewItem(string type = SearchItemTypes.Case) =>
        new("item-1", Guid.NewGuid(), "Smith v Jones", "Contract dispute", type);

    [Fact]
    public async Task A_missing_index_is_created_with_exact_match_keywords_and_full_text_fields()
    {
        await _index.EnsureCreatedAsync();

        var create = _elastic.Requests.Should().ContainSingle(r => r.Method == "PUT" && r.Path == "/legal-items-v1").Subject;
        var properties = create.Json.GetProperty("mappings").GetProperty("properties");
        properties.GetProperty("tenantId").GetProperty("type").GetString().Should().Be("keyword");
        properties.GetProperty("type").GetProperty("type").GetString().Should().Be("keyword");
        properties.GetProperty("id").GetProperty("type").GetString().Should().Be("keyword");
        properties.GetProperty("title").GetProperty("type").GetString().Should().Be("text");
        properties.GetProperty("description").GetProperty("type").GetString().Should().Be("text");
        properties.GetProperty("lastModified").GetProperty("type").GetString().Should().Be("date");
        properties.GetProperty("ownerId").GetProperty("type").GetString().Should().Be("keyword");
    }

    [Fact]
    public async Task An_index_from_an_earlier_build_keeps_its_contents_and_gains_the_owner_field()
    {
        _elastic.IndexExists = true;

        await _index.EnsureCreatedAsync();

        _elastic.Requests.Select(r => $"{r.Method} {r.Path}").Should().Equal("HEAD /legal-items-v1", "PUT /legal-items-v1/_mapping");
        _elastic.Requests.Last().Json.GetProperty("properties").GetProperty("ownerId").GetProperty("type").GetString()
            .Should().Be("keyword");
    }

    [Fact]
    public async Task Once_the_index_is_known_to_exist_it_is_not_checked_again()
    {
        await _index.EnsureCreatedAsync();
        var requestsAfterFirstCall = _elastic.Requests.Count;

        await _index.EnsureCreatedAsync();
        await _index.EnsureCreatedAsync();

        _elastic.Requests.Should().HaveCount(requestsAfterFirstCall);
    }

    [Fact]
    public async Task Losing_a_race_to_create_the_index_is_not_an_error()
    {
        _elastic.CreateReportsAlreadyExists = true;

        var act = () => _index.EnsureCreatedAsync();

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task A_failure_creating_the_index_is_reported_not_swallowed()
    {
        _elastic.FailWithStatus = 500;

        var act = () => _index.EnsureCreatedAsync();

        await act.Should().ThrowAsync<SearchIndexException>().WithMessage("*create index*simulated failure*");
    }

    [Fact]
    public async Task Indexing_creates_the_index_first_then_stores_the_item_under_its_own_id()
    {
        var item = NewItem();

        await _index.IndexAsync(item);

        _elastic.Requests.Select(r => $"{r.Method} {r.Path}").Should().Equal(
            "HEAD /legal-items-v1", "PUT /legal-items-v1", "PUT /legal-items-v1/_mapping", "PUT /legal-items-v1/_doc/item-1");
        var document = _elastic.Requests.Last().Json;
        document.GetProperty("tenantId").GetGuid().Should().Be(item.TenantId);
        document.GetProperty("type").GetString().Should().Be("Case");
        document.GetProperty("title").GetString().Should().Be("Smith v Jones");
    }

    [Fact]
    public async Task A_rejected_document_is_reported_so_the_message_can_be_retried_instead_of_being_acknowledged_and_lost()
    {
        _elastic.IndexExists = true;
        await _index.EnsureCreatedAsync();
        _elastic.FailWithStatus = 500;

        var act = () => _index.IndexAsync(NewItem());

        await act.Should().ThrowAsync<SearchIndexException>().WithMessage("*index Case 'item-1'*");
    }

    [Fact]
    public async Task A_search_is_limited_to_the_tenant_and_type_with_exact_matches_and_paged()
    {
        _elastic.IndexExists = true;
        var tenant = Guid.NewGuid();

        await _index.SearchAsync(new SearchQuery(tenant, "smith", SearchItemTypes.Case, From: 20, Size: 10));

        var search = _elastic.Requests.Single(r => r.Path == "/legal-items-v1/_search").Json;
        search.GetProperty("from").GetInt32().Should().Be(20);
        search.GetProperty("size").GetInt32().Should().Be(10);

        var bool_ = search.GetProperty("query").GetProperty("bool");
        var match = Clauses(bool_.GetProperty("must")).Single().GetProperty("multi_match");
        match.GetProperty("query").GetString().Should().Be("smith");
        match.GetProperty("fuzziness").GetString().Should().Be("AUTO");
        match.GetProperty("fields").EnumerateArray().Select(f => f.GetString()).Should().BeEquivalentTo("title", "description");

        var terms = Clauses(bool_.GetProperty("filter"))
            .Select(filter => filter.GetProperty("term").EnumerateObject().Single())
            .ToDictionary(term => term.Name, term => ValueOf(term.Value));
        terms.Should().Equal(new Dictionary<string, string?> { ["tenantId"] = tenant.ToString(), ["type"] = "Case" });
    }

    [Fact]
    public async Task Without_a_type_only_the_tenant_filter_applies()
    {
        _elastic.IndexExists = true;
        var tenant = Guid.NewGuid();

        await _index.SearchAsync(new SearchQuery(tenant, "smith", Type: null, From: 0, Size: 20));

        var filters = Clauses(_elastic.Requests.Single(r => r.Path == "/legal-items-v1/_search").Json
            .GetProperty("query").GetProperty("bool").GetProperty("filter"));
        filters.Should().ContainSingle().Which.GetProperty("term").TryGetProperty("tenantId", out _).Should().BeTrue();
    }

    [Fact]
    public async Task A_search_for_one_owner_is_also_limited_by_an_exact_match_on_them()
    {
        _elastic.IndexExists = true;
        var owner = Guid.NewGuid();

        await _index.SearchAsync(new SearchQuery(Guid.NewGuid(), "smith", Type: null, From: 0, Size: 20, OwnerId: owner));

        var filters = Clauses(_elastic.Requests.Single(r => r.Path == "/legal-items-v1/_search").Json
            .GetProperty("query").GetProperty("bool").GetProperty("filter"));
        var terms = filters.Select(filter => filter.GetProperty("term").EnumerateObject().Single())
            .ToDictionary(term => term.Name, term => ValueOf(term.Value));
        terms.Should().ContainKey("tenantId");
        terms.Should().Contain("ownerId", owner.ToString());
    }

    [Fact]
    public async Task Search_returns_the_stored_items()
    {
        _elastic.IndexExists = true;
        _elastic.SearchResponse = """
            {"took":1,"timed_out":false,"_shards":{"total":1,"successful":1,"skipped":0,"failed":0},
             "hits":{"total":{"value":1,"relation":"eq"},"max_score":1.0,"hits":[
               {"_index":"legal-items-v1","_id":"7","_score":1.0,"_source":
                 {"id":"7","tenantId":"3fa85f64-5717-4562-b3fc-2c963f66afa6","title":"Smith v Jones","description":"Dispute","type":"Case","lastModified":"2024-01-02T03:04:05Z"}}]}}
            """;

        var results = await _index.SearchAsync(new SearchQuery(Guid.NewGuid(), "smith", null, 0, 20));

        var item = results.Should().ContainSingle().Subject;
        item.Id.Should().Be("7");
        item.Type.Should().Be("Case");
        item.TenantId.Should().Be(Guid.Parse("3fa85f64-5717-4562-b3fc-2c963f66afa6"));
    }

    [Fact]
    public async Task A_failed_search_is_reported()
    {
        _elastic.IndexExists = true;
        await _index.EnsureCreatedAsync();
        _elastic.FailWithStatus = 503;

        var act = () => _index.SearchAsync(new SearchQuery(Guid.NewGuid(), "x", null, 0, 20));

        await act.Should().ThrowAsync<SearchIndexException>().WithMessage("*run the search*");
    }

    // The client writes a single clause as a bare object and several as an array; Elasticsearch accepts both.
    private static List<System.Text.Json.JsonElement> Clauses(System.Text.Json.JsonElement element) =>
        element.ValueKind == System.Text.Json.JsonValueKind.Array ? element.EnumerateArray().ToList() : [element];

    // A term value may be serialized as a bare string or as { "value": "..." }.
    private static string? ValueOf(System.Text.Json.JsonElement term) =>
        term.ValueKind == System.Text.Json.JsonValueKind.String ? term.GetString() : term.GetProperty("value").GetString();
}

public class FakeSearchIndex : ISearchIndex
{
    public List<SearchItem> Indexed { get; } = [];
    public SearchQuery? LastQuery { get; private set; }
    public Exception? Failure { get; set; }
    public IReadOnlyList<SearchItem> Results { get; set; } = [];

    public Task EnsureCreatedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task IndexAsync(SearchItem item, CancellationToken cancellationToken = default)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Indexed.Add(item);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SearchItem>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default)
    {
        LastQuery = query;
        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult(Results);
    }
}

public class SearchEndpointTests
{
    private readonly FakeSearchIndex _index = new();
    private readonly UserContext _user = TestUsers.Create(Guid.NewGuid(), Roles.Attorney);

    private async Task<HttpResponseSnapshot> SearchAsync(string? q, string? type = null, int? from = null, int? size = null, UserContext? user = null) =>
        await TestHttp.ExecuteAsync(await SearchEndpoints.SearchAsync(q, type, from, size, user ?? _user, _index, NullLoggerFactory.Instance));

    [Fact]
    public async Task The_search_is_scoped_to_the_callers_tenant()
    {
        await SearchAsync("smith");

        _index.LastQuery!.TenantId.Should().Be(_user.TenantId);
        _index.LastQuery.Text.Should().Be("smith");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_search_text_is_rejected(string? q)
    {
        (await SearchAsync(q)).StatusCode.Should().Be(400);
        _index.LastQuery.Should().BeNull();
    }

    [Theory]
    [InlineData(null, null, 0, SearchEndpoints.DefaultPageSize)]
    [InlineData(5, 10, 5, 10)]
    [InlineData(-3, 1000, 0, SearchEndpoints.MaxPageSize)]
    [InlineData(0, 0, 0, 1)]
    public async Task Paging_is_bounded_so_one_request_cannot_ask_for_everything(int? from, int? size, int expectedFrom, int expectedSize)
    {
        await SearchAsync("x", from: from, size: size);

        _index.LastQuery!.From.Should().Be(expectedFrom);
        _index.LastQuery.Size.Should().Be(expectedSize);
    }

    [Theory]
    [InlineData(Roles.Attorney)]
    [InlineData(Roles.ComplianceOfficer)]
    public async Task Staff_and_compliance_officers_search_all_of_the_organization(string role)
    {
        await SearchAsync("smith", user: TestUsers.Create(Guid.NewGuid(), role));

        _index.LastQuery!.OwnerId.Should().BeNull();
    }

    [Fact]
    public async Task A_client_searches_only_what_they_own()
    {
        var client = TestUsers.Create(Guid.NewGuid(), Roles.Client);

        await SearchAsync("smith", user: client);

        _index.LastQuery!.OwnerId.Should().Be(client.UserId);
        _index.LastQuery.TenantId.Should().Be(client.TenantId);
    }

    [Fact]
    public async Task The_type_filter_is_passed_through_and_a_blank_one_is_ignored()
    {
        await SearchAsync("x", type: "Document");
        _index.LastQuery!.Type.Should().Be("Document");

        await SearchAsync("x", type: " ");
        _index.LastQuery!.Type.Should().BeNull();
    }

    [Fact]
    public async Task Results_are_returned_as_json()
    {
        _index.Results = [new SearchItem("1", _user.TenantId, "Smith v Jones", "Dispute", SearchItemTypes.Case)];

        var response = await SearchAsync("smith");

        response.StatusCode.Should().Be(200);
        response.Json[0].GetProperty("title").GetString().Should().Be("Smith v Jones");
    }

    [Fact]
    public async Task When_the_index_is_unavailable_the_caller_gets_503_without_the_internal_cause()
    {
        _index.Failure = new SearchIndexException("Elasticsearch could not run the search: connection refused to 10.0.0.5:9200");

        var response = await SearchAsync("smith");

        response.StatusCode.Should().Be(503);
        response.Body.Should().NotContain("10.0.0.5").And.NotContain("connection refused");
    }
}

public class SearchConsumerTests
{
    private static async Task<(ServiceProvider Provider, ITestHarness Harness, FakeSearchIndex Index)> StartAsync()
    {
        var index = new FakeSearchIndex();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ISearchIndex>(index);
        services.AddMassTransitTestHarness(x =>
        {
            x.AddConsumer<WorkflowStepAssignedConsumer>();
            x.AddConsumer<WorkflowCompletedConsumer>();
            x.AddConsumer<CaseCreatedConsumer>();
            x.AddConsumer<DocumentVersionUploadedConsumer>();
        });

        var provider = services.BuildServiceProvider(validateScopes: true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        return (provider, harness, index);
    }

    [Fact]
    public async Task A_new_case_becomes_a_searchable_case_item()
    {
        var (provider, harness, index) = await StartAsync();
        await using var _ = provider;
        var caseId = Guid.NewGuid();
        var tenant = Guid.NewGuid();

        var client = Guid.NewGuid();

        await harness.PublishAndWaitAsync(new CaseCreatedIntegrationEvent { CaseId = caseId, TenantId = tenant, Title = "Smith v Jones", Description = "Contract dispute", CaseNumber = "CASE-9", ClientId = client });

        var item = index.Indexed.Should().ContainSingle().Subject;
        item.Id.Should().Be(caseId.ToString());
        item.TenantId.Should().Be(tenant);
        item.Type.Should().Be(SearchItemTypes.Case);
        item.Title.Should().Be("Smith v Jones");
        item.Description.Should().Contain("CASE-9").And.Contain("Contract dispute");
        item.OwnerId.Should().Be(client);
    }

    [Fact]
    public async Task An_uploaded_document_is_searchable_and_a_new_version_replaces_its_entry()
    {
        var (provider, harness, index) = await StartAsync();
        await using var _ = provider;
        var documentId = Guid.NewGuid();
        var tenant = Guid.NewGuid();

        await harness.PublishAndWaitAsync(new DocumentVersionUploadedIntegrationEvent { DocumentId = documentId, VersionId = Guid.NewGuid(), TenantId = tenant, Title = "Master agreement", Category = "Contract", FileName = "v1.pdf", VersionNumber = 1 });
        await harness.PublishAndWaitAsync(new DocumentVersionUploadedIntegrationEvent { DocumentId = documentId, VersionId = Guid.NewGuid(), TenantId = tenant, Title = "Master agreement", Category = "Contract", FileName = "v2.pdf", VersionNumber = 2 });

        index.Indexed.Should().HaveCount(2).And.OnlyContain(i => i.Id == documentId.ToString() && i.Type == SearchItemTypes.Document,
            "both versions use the document id, so the second indexing replaces the first entry");
        index.Indexed.Last().Description.Should().Contain("v2.pdf").And.Contain("version 2");
        index.Indexed.Should().OnlyContain(i => i.OwnerId == null, "these events carry no owner, so no client may find the document");
    }

    [Fact]
    public async Task Workflow_events_become_workflow_items()
    {
        var (provider, harness, index) = await StartAsync();
        await using var _ = provider;
        var instance = Guid.NewGuid();
        var tenant = Guid.NewGuid();

        await harness.PublishAndWaitAsync(new WorkflowStepAssignedIntegrationEvent { WorkflowInstanceId = instance, TenantId = tenant, StepName = "Review", AssignedRole = "Attorney", EntityType = "Case", EntityId = Guid.NewGuid() });
        await harness.PublishAndWaitAsync(new WorkflowCompletedIntegrationEvent { WorkflowInstanceId = instance, TenantId = tenant, Title = "Contract review", Status = "Approved", EntityType = "Case", EntityId = Guid.NewGuid() });

        index.Indexed.Should().HaveCount(2).And.OnlyContain(i => i.Id == instance.ToString() && i.Type == SearchItemTypes.Workflow && i.TenantId == tenant);
    }

    [Fact]
    public async Task When_indexing_fails_the_consumer_faults_instead_of_acknowledging_the_message()
    {
        var (provider, harness, index) = await StartAsync();
        await using var _ = provider;
        index.Failure = new SearchIndexException("cluster unavailable");

        await harness.Bus.Publish(new CaseCreatedIntegrationEvent { CaseId = Guid.NewGuid(), TenantId = Guid.NewGuid(), Title = "t" });

        (await harness.Published.Any<Fault<CaseCreatedIntegrationEvent>>()).Should().BeTrue();
        index.Indexed.Should().BeEmpty();
    }
}
