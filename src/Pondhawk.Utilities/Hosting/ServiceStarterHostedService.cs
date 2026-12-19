// Copyright (c) Pond Hawk Technologies Inc. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Pondhawk.Utilities.Hosting;

internal sealed partial class ServiceStarterHostedService : IHostedService
{
    private readonly IServiceProvider _provider;
    private readonly IEnumerable<ServiceStartDescriptor> _descriptors;
    private readonly ILogger _logger;
    private List<(ServiceStartDescriptor Descriptor, object Service)> _resolved = [];

    public ServiceStarterHostedService(
        IServiceProvider provider,
        IEnumerable<ServiceStartDescriptor> descriptors,
        ILoggerFactory loggerFactory)
    {
        _provider = provider;
        _descriptors = descriptors;
        _logger = loggerFactory.CreateLogger<ServiceStarterHostedService>();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var descriptors = _descriptors.ToList();
        LogStarting(descriptors.Count);

        foreach (var descriptor in descriptors)
        {
            var serviceName = descriptor.ServiceType.Name;
            try
            {
                var service = _provider.GetService(descriptor.ServiceType);

                if (service is null)
                {
                    LogServiceNotResolved(serviceName);
                    continue;
                }

                // Added before the start action runs: a service that fails to start still gets its stop action.
                _resolved.Add((descriptor, service));

                LogServiceStarting(serviceName);
                await descriptor.StartAction(service, cancellationToken).ConfigureAwait(false);
                LogServiceStarted(serviceName);
            }
            catch (Exception ex)
            {
                LogServiceStartFailed(serviceName, ex);

                // The host does not call StopAsync when a start fails, so clean up here.
                // The start token may be canceled already, and the stop actions must still run.
                await StopAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }

        LogStarted(descriptors.Count);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Use the instances resolved at start: the provider may already be disposed when the host stops.
        // Take the list, so a repeated stop does not run the stop actions again.
        var resolved = Interlocked.Exchange(ref _resolved, []);
        LogStopping(resolved.Count);

        foreach (var (descriptor, service) in Enumerable.Reverse(resolved))
        {
            var serviceName = descriptor.ServiceType.Name;

            LogServiceStopping(serviceName);
            try
            {
                await descriptor.StopAction(service, cancellationToken).ConfigureAwait(false);
                LogServiceStopped(serviceName);
            }
            catch (Exception ex)
            {
                LogServiceStopFailed(serviceName, ex);
            }
        }

        LogStopped(resolved.Count);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting {Count} registered service(s)")]
    private partial void LogStarting(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Started {Count} registered service(s)")]
    private partial void LogStarted(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting service {ServiceName}")]
    private partial void LogServiceStarting(string serviceName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Started service {ServiceName}")]
    private partial void LogServiceStarted(string serviceName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Service {ServiceName} could not be resolved")]
    private partial void LogServiceNotResolved(string serviceName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping {Count} registered service(s)")]
    private partial void LogStopping(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping service {ServiceName}")]
    private partial void LogServiceStopping(string serviceName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopped service {ServiceName}")]
    private partial void LogServiceStopped(string serviceName);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service {ServiceName} failed to start")]
    private partial void LogServiceStartFailed(string serviceName, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service {ServiceName} failed to stop")]
    private partial void LogServiceStopFailed(string serviceName, Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopped {Count} registered service(s)")]
    private partial void LogStopped(int count);
}
