using Amazon;
using Amazon.Route53Domains;
using Amazon.Route53Domains.Model;
using Amazon.Runtime;
using Soenneker.Aws.Route53.DomainsClientUtil.Abstract;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Aws.Route53.Domains.Tests;

internal sealed class FakeDomainsClient : AmazonRoute53DomainsClient, IRoute53DomainsClientUtil
{
    public GetDomainDetailResponse Detail { get; } = new();
    public DisassociateDelegationSignerFromDomainRequest? Removal { get; private set; }

    public FakeDomainsClient() : base(new AnonymousAWSCredentials(), RegionEndpoint.USEast1)
    {
    }

    public AmazonRoute53DomainsClient GetSync(CancellationToken cancellationToken = default) => this;

    public ValueTask<AmazonRoute53DomainsClient> Get(CancellationToken cancellationToken = default) => new(this);

    ValueTask IAsyncDisposable.DisposeAsync()
    {
        Dispose();
        return default;
    }

    public override Task<GetDomainDetailResponse> GetDomainDetailAsync(GetDomainDetailRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(Detail);

    public override Task<DisassociateDelegationSignerFromDomainResponse> DisassociateDelegationSignerFromDomainAsync(
        DisassociateDelegationSignerFromDomainRequest request, CancellationToken cancellationToken = default)
    {
        Removal = request;
        return Task.FromResult(new DisassociateDelegationSignerFromDomainResponse());
    }

    public override Task<ListDomainsResponse> ListDomainsAsync(ListDomainsRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(new ListDomainsResponse());

    public override Task<ListOperationsResponse> ListOperationsAsync(ListOperationsRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(new ListOperationsResponse());
}
