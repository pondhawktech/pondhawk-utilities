// Copyright (c) Pond Hawk Technologies Inc. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pondhawk.Utilities.Hosting;
using Shouldly;
using Xunit;

namespace Pondhawk.Utilities.Tests.Hosting;

public class ServiceStarterTests
{

    // ========== Test service ==========

    private class CounterService
    {
        public int StartCount { get; set; }
        public int StopCount { get; set; }

        public void Start() => StartCount++;
        public void Stop() => StopCount++;
    }

    private class AsyncService
    {
        public bool Started { get; set; }
        public bool Stopped { get; set; }
        public CancellationToken ReceivedToken { get; set; }

        public async Task StartAsync(CancellationToken ct)
        {
            ReceivedToken = ct;
            await Task.Delay(1, ct);
            Started = true;
        }

        public async Task StopAsync(CancellationToken ct)
        {
            await Task.Delay(1, ct);
            Stopped = true;
        }
    }

    private class NeverStartedService;

    private class BrokenService
    {
        public BrokenService() => throw new InvalidOperationException("constructor failed");
    }


    // ========== Registration ==========

    [Fact]
    public void AddSingletonWithStart_RegistersSingleton()
    {
        var services = new ServiceCollection();

        services.AddSingletonWithStart<CounterService>(s => s.Start());

        var provider = services.BuildServiceProvider();
        var svc = provider.GetService<CounterService>();

        svc.ShouldNotBeNull();
    }

    [Fact]
    public void AddSingletonWithStart_RegistersHostedService()
    {
        var services = new ServiceCollection();

        services.AddSingletonWithStart<CounterService>(s => s.Start());

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>();

        hosted.ShouldContain(h => h is ServiceStarterHostedService);
    }

    [Fact]
    public void AddSingletonWithStart_MultipleServices_RegistersOneHostedService()
    {
        var services = new ServiceCollection();

        services.AddSingletonWithStart<CounterService>(s => s.Start());
        services.AddSingletonWithStart<AsyncService>((s, ct) => s.StartAsync(ct));

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>()
            .Where(h => h is ServiceStarterHostedService)
            .ToList();

        hosted.Count.ShouldBe(1);
    }


    // ========== Start ==========

    [Fact]
    public async Task Start_CallsStartAction()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(s => s.Start());

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);

        var svc = provider.GetRequiredService<CounterService>();
        svc.StartCount.ShouldBe(1);
    }

    [Fact]
    public async Task Start_AsyncAction_CallsStartAction()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<AsyncService>((s, ct) => s.StartAsync(ct));

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);

        var svc = provider.GetRequiredService<AsyncService>();
        svc.Started.ShouldBeTrue();
    }

    [Fact]
    public async Task Start_MultipleServices_StartsAll()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(s => s.Start());
        services.AddSingletonWithStart<AsyncService>((s, ct) => s.StartAsync(ct));

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);

        provider.GetRequiredService<CounterService>().StartCount.ShouldBe(1);
        provider.GetRequiredService<AsyncService>().Started.ShouldBeTrue();
    }

    [Fact]
    public async Task Start_PassesCancellationToken()
    {
        var services = new ServiceCollection();
        using var cts = new CancellationTokenSource();
        services.AddSingletonWithStart<AsyncService>((s, ct) => s.StartAsync(ct));

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(cts.Token);

        provider.GetRequiredService<AsyncService>().ReceivedToken.ShouldBe(cts.Token);
    }


    // ========== Stop ==========

    [Fact]
    public async Task Stop_CallsStopAction()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(s => s.Start(), s => s.Stop());

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);

        var svc = provider.GetRequiredService<CounterService>();
        svc.StartCount.ShouldBe(1);
        svc.StopCount.ShouldBe(1);
    }

    [Fact]
    public async Task Stop_AsyncAction_CallsStopAction()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<AsyncService>(
            (s, ct) => s.StartAsync(ct),
            (s, ct) => s.StopAsync(ct));

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);

        var svc = provider.GetRequiredService<AsyncService>();
        svc.Started.ShouldBeTrue();
        svc.Stopped.ShouldBeTrue();
    }

    [Fact]
    public async Task Stop_NoStopAction_DoesNotThrow()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(s => s.Start());

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None); // should be no-op
    }

    [Fact]
    public async Task Stop_ReverseOrder()
    {
        var order = new List<string>();

        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(
            s => { },
            s => order.Add("counter"));
        services.AddSingletonWithStart<AsyncService>(
            (s, ct) => Task.CompletedTask,
            (s, ct) => { order.Add("async"); return Task.CompletedTask; });

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);

        order.ShouldBe(["async", "counter"]);
    }

    [Fact]
    public async Task Stop_ProviderDisposed_StillRunsStopAction()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(s => s.Start(), s => s.Stop());

        var provider = services.BuildServiceProvider();
        var svc = provider.GetRequiredService<CounterService>();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);
        await provider.DisposeAsync();

        await hosted.StopAsync(CancellationToken.None);

        svc.StopCount.ShouldBe(1);
    }

    [Fact]
    public async Task Stop_CalledTwice_RunsStopActionOnce()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(s => s.Start(), s => s.Stop());

        var provider = services.BuildServiceProvider();
        var svc = provider.GetRequiredService<CounterService>();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);

        svc.StopCount.ShouldBe(1);
    }


    // ========== Failed start ==========

    [Fact]
    public async Task Start_ActionFails_StopsResolvedServicesInReverseAndThrows()
    {
        var calls = new List<string>();

        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(
            _ => calls.Add("start counter"),
            _ => calls.Add("stop counter"));
        services.AddSingletonWithStart<AsyncService>(
            _ => throw new InvalidOperationException("start failed"),
            _ => calls.Add("stop async"));
        services.AddSingletonWithStart<NeverStartedService>(
            _ => calls.Add("start never"),
            _ => calls.Add("stop never"));

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => hosted.StartAsync(CancellationToken.None));
        await hosted.StopAsync(CancellationToken.None); // must not run the stop actions again

        ex.Message.ShouldBe("start failed");
        calls.ShouldBe(["start counter", "stop async", "stop counter"]);
    }

    [Fact]
    public async Task Start_ServiceCannotBeCreated_StopsStartedServicesAndThrows()
    {
        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(s => s.Start(), s => s.Stop());
        services.AddSingletonWithStart<BrokenService>(_ => { });

        var provider = services.BuildServiceProvider();
        var svc = provider.GetRequiredService<CounterService>();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => hosted.StartAsync(CancellationToken.None));

        ex.Message.ShouldBe("constructor failed");
        svc.StopCount.ShouldBe(1);
    }

    [Fact]
    public async Task Start_Canceled_StopActionGetsUsableTokenAndThrows()
    {
        using var cts = new CancellationTokenSource();
        var stopTokenCanceled = true;

        var services = new ServiceCollection();
        services.AddSingletonWithStart<CounterService>(
            (_, ct) => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; },
            (_, ct) => { stopTokenCanceled = ct.IsCancellationRequested; return Task.CompletedTask; });

        var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single(h => h is ServiceStarterHostedService);

        await Should.ThrowAsync<OperationCanceledException>(() => hosted.StartAsync(cts.Token));

        stopTokenCanceled.ShouldBeFalse();
    }


    // ========== Host integration ==========

    [Fact]
    public async Task FullHost_StartsAndStopsServices()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingletonWithStart<CounterService>(s => s.Start(), s => s.Stop());

        using var host = builder.Build();

        await host.StartAsync();

        var svc = host.Services.GetRequiredService<CounterService>();
        svc.StartCount.ShouldBe(1);

        await host.StopAsync();

        svc.StopCount.ShouldBe(1);
    }

    [Fact]
    public async Task FullHost_StartActionFails_HostDoesNotStart()
    {
        var builder = Host.CreateApplicationBuilder();
        var stopCount = 0;
        builder.Services.AddSingletonWithStart<CounterService>(
            _ => throw new InvalidOperationException("start failed"),
            _ => stopCount++);

        using var host = builder.Build();

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => host.StartAsync());

        ex.Message.ShouldBe("start failed");
        stopCount.ShouldBe(1);
    }
}
