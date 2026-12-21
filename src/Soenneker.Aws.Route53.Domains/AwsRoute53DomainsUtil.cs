using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Route53Domains;
using Amazon.Route53Domains.Model;
using Microsoft.Extensions.Logging;
using Soenneker.Aws.Route53.Domains.Abstract;
using Soenneker.Aws.Route53.DomainsClientUtil.Abstract;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using Soenneker.Utils.Delay;

namespace Soenneker.Aws.Route53.Domains;

public sealed class AwsRoute53DomainsUtil : IAwsRoute53DomainsUtil
{
    private readonly IRoute53DomainsClientUtil _domainsClientUtil;
    private readonly ILogger<AwsRoute53DomainsUtil> _logger;

    private const int _initialPollIntervalMs = 1000; // Start with 1 second
    private const int _maxPollIntervalMs = 30000; // Max 30 seconds between polls
    private const int _maxRetries = 60; // Maximum number of poll attempts

    public AwsRoute53DomainsUtil(IRoute53DomainsClientUtil domainsClientUtil, ILogger<AwsRoute53DomainsUtil> logger)
    {
        _domainsClientUtil = domainsClientUtil;
        _logger = logger;
    }

    public async ValueTask Register(string domainName, int durationInYears, ContactDetail contact, bool wait = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));
        if (durationInYears < 1)
            throw new ArgumentException("Duration must be at least 1 year.", nameof(durationInYears));
        ArgumentNullException.ThrowIfNull(contact);

        var request = new RegisterDomainRequest
        {
            DomainName = domainName,
            DurationInYears = durationInYears,
            AdminContact = contact,
            RegistrantContact = contact,
            TechContact = contact,
            PrivacyProtectAdminContact = true,
            PrivacyProtectRegistrantContact = true,
            PrivacyProtectTechContact = true
        };

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logRegister(_logger, domainName, durationInYears, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            RegisterDomainResponse? response = await client.RegisterDomainAsync(request, cancellationToken).NoSync();
            if (_logger.IsEnabled(LogLevel.Information))
                _logRegistered(_logger, domainName, response.OperationId, null);

            if (wait)
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                    _logWaiting(_logger, domainName, null);
                await WaitForOperation(response.OperationId, cancellationToken);
                if (_logger.IsEnabled(LogLevel.Information))
                    _logRegistrationComplete(_logger, domainName, null);
            }
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[Register] Failed to register domain {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask UpdateNameservers(string domainName, List<string> nameservers, bool wait = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));
        if (nameservers == null || nameservers.Count == 0)
            throw new ArgumentException("At least one nameserver must be provided.", nameof(nameservers));

        var parsedNameservers = new List<Nameserver>(nameservers.Count);

        for (var i = 0; i < nameservers.Count; i++)
        {
            string ns = nameservers[i];
            if (string.IsNullOrWhiteSpace(ns))
                continue;

            parsedNameservers.Add(new Nameserver { Name = ns });
        }

        if (parsedNameservers.Count == 0)
            throw new ArgumentException("At least one non-empty nameserver must be provided.", nameof(nameservers));

        var request = new UpdateDomainNameserversRequest
        {
            DomainName = domainName,
            Nameservers = parsedNameservers
        };

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logUpdateNameservers(_logger, domainName, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            UpdateDomainNameserversResponse? response = await client.UpdateDomainNameserversAsync(request, cancellationToken).NoSync();
            if (_logger.IsEnabled(LogLevel.Information))
                _logNameserversUpdated(_logger, response.OperationId, null);

            if (wait)
                await WaitForOperation(response.OperationId, cancellationToken);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[Nameservers] Failed to update nameservers for {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask DisableAutoRenew(string domainName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));

        var request = new DisableDomainAutoRenewRequest
        {
            DomainName = domainName
        };

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logDisableRenew(_logger, domainName, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            DisableDomainAutoRenewResponse? response = await client.DisableDomainAutoRenewAsync(request, cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[AutoRenew] Failed to disable auto-renew for {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask EnableAutoRenew(string domainName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));

        var request = new EnableDomainAutoRenewRequest
        {
            DomainName = domainName
        };

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logEnableRenew(_logger, domainName, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            EnableDomainAutoRenewResponse? response = await client.EnableDomainAutoRenewAsync(request, cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[AutoRenew] Failed to enable auto-renew for {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask<GetDomainDetailResponse> Get(string domainName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logGetDetail(_logger, domainName, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            var request = new GetDomainDetailRequest {DomainName = domainName};
            GetDomainDetailResponse? response = await client.GetDomainDetailAsync(request, cancellationToken).NoSync();

            if (_logger.IsEnabled(LogLevel.Information))
                _logGotDetail(_logger, domainName, null);
            return response;
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[GetDetail] Failed to get details for domain {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask UpdateContact(string domainName, ContactDetail adminContact, ContactDetail registrantContact, ContactDetail techContact,
        bool wait = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));
        ArgumentNullException.ThrowIfNull(adminContact);
        ArgumentNullException.ThrowIfNull(registrantContact);
        ArgumentNullException.ThrowIfNull(techContact);

        var request = new UpdateDomainContactRequest
        {
            DomainName = domainName,
            AdminContact = adminContact,
            RegistrantContact = registrantContact,
            TechContact = techContact,
        };

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logUpdateContact(_logger, domainName, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            UpdateDomainContactResponse? response = await client.UpdateDomainContactAsync(request, cancellationToken).NoSync();
            if (_logger.IsEnabled(LogLevel.Information))
                _logContactUpdated(_logger, response.OperationId, null);

            if (wait)
                await WaitForOperation(response.OperationId, cancellationToken);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[UpdateContact] Failed to update contact for {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask<List<DomainSummary>> GetAll(CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation("[GetAll] Retrieving list of domains");
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            List<DomainSummary>? domains = null;
            string? nextPageMarker = null;

            do
            {
                var request = new ListDomainsRequest {Marker = nextPageMarker};
                ListDomainsResponse? response = await client.ListDomainsAsync(request, cancellationToken).NoSync();
                if (response.Domains is { Count: > 0 } page)
                {
                    if (domains == null) domains = page;
                    else domains.AddRange(page);
                }
                nextPageMarker = response.NextPageMarker;
            } while (!string.IsNullOrEmpty(nextPageMarker));

            if (_logger.IsEnabled(LogLevel.Information))
                _logGotDomains(_logger, domains?.Count ?? 0, null);
            return domains ?? [];
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[GetAll] Failed to retrieve domains: {Error}", ex.Message);
            throw;
        }
    }

    public async ValueTask<bool> IsAvailable(string domainName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logCheckAvailability(_logger, domainName, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            var request = new CheckDomainAvailabilityRequest {DomainName = domainName};
            CheckDomainAvailabilityResponse? response = await client.CheckDomainAvailabilityAsync(request, cancellationToken).NoSync();

            if (_logger.IsEnabled(LogLevel.Information))
                _logAvailability(_logger, domainName, response.Availability, null);
            return response.Availability == DomainAvailability.AVAILABLE;
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[Availability] Failed to check availability for domain {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask<List<OperationSummary>> ListOperations(CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation("[ListOperations] Retrieving list of operations");
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            List<OperationSummary>? operations = null;
            string? nextPageMarker = null;

            do
            {
                var request = new ListOperationsRequest {Marker = nextPageMarker};
                ListOperationsResponse? response = await client.ListOperationsAsync(request, cancellationToken).NoSync();
                if (response.Operations is { Count: > 0 } page)
                {
                    if (operations == null) operations = page;
                    else operations.AddRange(page);
                }
                nextPageMarker = response.NextPageMarker;
            } while (!string.IsNullOrEmpty(nextPageMarker));

            if (_logger.IsEnabled(LogLevel.Information))
                _logGotOperations(_logger, operations?.Count ?? 0, null);
            return operations ?? [];
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[ListOperations] Failed to retrieve operations: {Error}", ex.Message);
            throw;
        }
    }

    public async ValueTask<GetOperationDetailResponse> GetOperationDetail(string operationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(operationId))
            throw new ArgumentException("OperationId must be provided.", nameof(operationId));

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logGetOperation(_logger, operationId, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            var request = new GetOperationDetailRequest {OperationId = operationId};
            GetOperationDetailResponse? response = await client.GetOperationDetailAsync(request, cancellationToken).NoSync();

            if (_logger.IsEnabled(LogLevel.Information))
                _logOperationStatus(_logger, operationId, response.Status, null);
            return response;
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[OperationDetail] Failed to get details for operation {OperationId}: {Error}", operationId, ex.Message);
            throw;
        }
    }

    public async ValueTask AddDsRecord(string domainName, int flags, int algorithm, string publicKey, bool wait = false,  CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));
        if (string.IsNullOrWhiteSpace(publicKey))
            throw new ArgumentException("PublicKey must be provided.", nameof(publicKey));

        var request = new AssociateDelegationSignerToDomainRequest
        {
            DomainName = domainName,
            SigningAttributes = new DnssecSigningAttributes
            {
                Flags = flags,
                Algorithm = algorithm,
                PublicKey = publicKey
            }
        };

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logAddSigner(_logger, domainName, null);
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            AssociateDelegationSignerToDomainResponse? response = await client.AssociateDelegationSignerToDomainAsync(request, cancellationToken).NoSync();
            if (_logger.IsEnabled(LogLevel.Information))
                _logSignerAdded(_logger, response.OperationId, null);

            if (wait)
                await WaitForOperation(response.OperationId, cancellationToken);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[DSRecord] Failed to add DS record for domain {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    public async ValueTask RemoveDsRecord(string domainName, bool wait = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new ArgumentException("Domain name must be provided.", nameof(domainName));

        try
        {
            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            var detail = await client.GetDomainDetailAsync(new GetDomainDetailRequest { DomainName = domainName }, cancellationToken).NoSync();
            if (detail.DnssecKeys is not [{ Id: string id }] || string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("Domain-only removal requires exactly one DS record with an ID.");

            var request = new DisassociateDelegationSignerFromDomainRequest { DomainName = domainName, Id = id };
            if (_logger.IsEnabled(LogLevel.Information))
                _logRemoveSigner(_logger, domainName, null);
            DisassociateDelegationSignerFromDomainResponse? response =
                await client.DisassociateDelegationSignerFromDomainAsync(request, cancellationToken).NoSync();
            if (_logger.IsEnabled(LogLevel.Information))
                _logSignerRemoved(_logger, response.OperationId, null);

            if (wait)
                await WaitForOperation(response.OperationId, cancellationToken);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
                _logger.LogError(ex, "[DSRecord] Failed to remove DS record for domain {Domain}: {Error}", domainName, ex.Message);
            throw;
        }
    }

    private async ValueTask WaitForOperation(string operationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(operationId))
            throw new ArgumentException("OperationId must be provided.", nameof(operationId));

        if (_logger.IsEnabled(LogLevel.Debug))
            _logPolling(_logger, operationId, null);

        var retryCount = 0;
        int currentPollInterval = _initialPollIntervalMs;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (retryCount >= _maxRetries)
            {
                var msg = $"Operation {operationId} timed out after {_maxRetries} retries";
                if (_logger.IsEnabled(LogLevel.Error))
                    _logger.LogError("[Wait] {Message}", msg);
                throw new TimeoutException(msg);
            }

            AmazonRoute53DomainsClient client = await _domainsClientUtil.Get(cancellationToken).NoSync();
            GetOperationDetailResponse? detailResponse = await client.GetOperationDetailAsync(
                                                                         new GetOperationDetailRequest {OperationId = operationId}, cancellationToken)
                                                                     .NoSync();

            OperationStatus? status = detailResponse.Status;
            if (_logger.IsEnabled(LogLevel.Debug))
                _logPollStatus(_logger, operationId, status, retryCount + 1,
                    _maxRetries, null);

            if (status == OperationStatus.SUCCESSFUL)
            {
                if (_logger.IsEnabled(LogLevel.Information))
                    _logSucceeded(_logger, operationId, null);
                return;
            }

            if (status == OperationStatus.FAILED || status == OperationStatus.ERROR)
            {
                string msg = detailResponse.Message ?? "Unknown AWS error";
                if (_logger.IsEnabled(LogLevel.Error))
                    _logger.LogError("[Wait] Operation {OperationId} failed: {Error}", operationId, msg);
                throw new InvalidOperationException($"AWS operation failed: {msg}");
            }

            // If still in SUBMITTED or IN_PROGRESS, wait and poll again with exponential backoff
            await DelayUtil.Delay(currentPollInterval, _logger, cancellationToken);

            // Increase the poll interval exponentially, but cap it at MaxPollIntervalMs
            currentPollInterval = Math.Min(currentPollInterval * 2, _maxPollIntervalMs);
            retryCount++;
        }
    }

    private static readonly Action<ILogger, string?, int, Exception?> _logRegister =
        LoggerMessage.Define<string?, int>(LogLevel.Information, default, "[Register] Initiating registration for domain {Domain} with {Years} year(s) duration",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, string?, Exception?> _logRegistered =
        LoggerMessage.Define<string?, string?>(LogLevel.Information, default, "[Register] Operation submitted for domain {Domain}. OperationId: {OperationId}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logWaiting =
        LoggerMessage.Define<string?>(LogLevel.Debug, default, "[Register] Waiting for operation completion for domain {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logRegistrationComplete =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[Register] Domain {Domain} registration completed successfully",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logUpdateNameservers =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[Nameservers] Updating nameservers for {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logNameserversUpdated =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[Nameservers] Operation submitted. OperationId: {OperationId}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logDisableRenew =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[AutoRenew] Disabling auto-renew for {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logEnableRenew =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[AutoRenew] Enabling auto-renew for {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logGetDetail =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[GetDetail] Retrieving detailed information for domain {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logGotDetail =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[GetDetail] Retrieved details for domain {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logUpdateContact =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[UpdateContact] Updating contact info for {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logContactUpdated =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[UpdateContact] Operation submitted. OperationId: {OperationId}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, int, Exception?> _logGotDomains =
        LoggerMessage.Define<int>(LogLevel.Information, default, "[GetAll] Retrieved {Count} domains",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logCheckAvailability =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[Availability] Checking availability for domain {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, DomainAvailability?, Exception?> _logAvailability =
        LoggerMessage.Define<string?, DomainAvailability?>(LogLevel.Information, default, "[Availability] Domain {Domain} availability: {Available}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, int, Exception?> _logGotOperations =
        LoggerMessage.Define<int>(LogLevel.Information, default, "[ListOperations] Retrieved {Count} operations",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logGetOperation =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[OperationDetail] Retrieving details for operation {OperationId}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, OperationStatus?, Exception?> _logOperationStatus =
        LoggerMessage.Define<string?, OperationStatus?>(LogLevel.Information, default, "[OperationDetail] Retrieved details for operation {OperationId}. Status: {Status}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logAddSigner =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[DSRecord] Adding DS record for domain {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logSignerAdded =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[DSRecord] Operation submitted. OperationId: {OperationId}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logRemoveSigner =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[DSRecord] Removing DS record for domain {Domain}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logSignerRemoved =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[DSRecord] Operation submitted. OperationId: {OperationId}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logPolling =
        LoggerMessage.Define<string?>(LogLevel.Debug, default, "[Wait] Beginning to poll for operation {OperationId}",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, OperationStatus?, int, int, Exception?> _logPollStatus =
        LoggerMessage.Define<string?, OperationStatus?, int, int>(LogLevel.Debug, default, "[Wait] Operation {OperationId} status: {Status} (Attempt {Attempt} of {MaxRetries})",
            new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string?, Exception?> _logSucceeded =
        LoggerMessage.Define<string?>(LogLevel.Information, default, "[Wait] Operation {OperationId} completed successfully",
            new LogDefineOptions { SkipEnabledCheck = true });
}
