using Amazon.Route53Domains.Model;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Soenneker.Aws.Route53.Domains.Abstract;
using Soenneker.Tests.HostedUnit;

namespace Soenneker.Aws.Route53.Domains.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public sealed class AwsRoute53DomainsUtilTests : HostedUnitTest
{
    private readonly IAwsRoute53DomainsUtil _util;

    public AwsRoute53DomainsUtilTests(Host host) : base(host)
    {
        _util = Resolve<IAwsRoute53DomainsUtil>(true);
    }

    [Test]
    public async ValueTask Rejects_nameserver_lists_without_a_value(CancellationToken cancellationToken)
    {
        Func<Task> act = async () => await _util.UpdateNameservers(
            "example.com",
            new List<string> {" ", "\t"},
            cancellationToken: cancellationToken);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Test]
    public async ValueTask Rejects_null_registration_contact(CancellationToken cancellationToken)
    {
        Func<Task> act = async () => await _util.Register(
            "example.com",
            1,
            null!,
            cancellationToken: cancellationToken);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Test]
    public async ValueTask Removes_only_the_identified_signer(CancellationToken cancellationToken)
    {
        using var client = new FakeDomainsClient();
        var util = new AwsRoute53DomainsUtil(client, NullLogger<AwsRoute53DomainsUtil>.Instance);
        Func<Task> remove = async () => await util.RemoveDsRecord("example.invalid", cancellationToken: cancellationToken);

        await remove.Should().ThrowAsync<InvalidOperationException>();
        client.Detail.DnssecKeys = [new DnssecKey { Id = "one" }, new DnssecKey { Id = "two" }];
        await remove.Should().ThrowAsync<InvalidOperationException>();
        client.Removal.Should().BeNull();

        client.Detail.DnssecKeys.RemoveAt(0);
        await remove();
        client.Removal!.Id.Should().Be("two");
        client.Removal.DomainName.Should().Be("example.invalid");
    }

    [Test]
    public async ValueTask Missing_page_collections_are_empty(CancellationToken cancellationToken)
    {
        using var client = new FakeDomainsClient();
        var util = new AwsRoute53DomainsUtil(client, NullLogger<AwsRoute53DomainsUtil>.Instance);
        (await util.GetAll(cancellationToken)).Should().BeEmpty();
        (await util.ListOperations(cancellationToken)).Should().BeEmpty();
    }
}
