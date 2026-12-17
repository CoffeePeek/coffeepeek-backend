using System.Diagnostics;
using System.Text.Json;
using CoffeePeek.MediaService.Services;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;

namespace CoffeePeek.MediaMemoryProbe;

/// <summary>Actual SDK, synthetic loopback HTTP only; run each mode in a fresh process.</summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var mode = args.ElementAtOrDefault(0) ?? "factory";
        if (mode is not ("factory" or "legacy")
            || !int.TryParse(args.ElementAtOrDefault(1) ?? "200", out var iterations)
            || iterations is < 1 or > 1000)
        {
            Console.Error.WriteLine("Usage: MediaMemoryProbe [factory|legacy] [iterations:1..1000]");
            return 2;
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var stub = new PolicyStub();
        using var client = mode == "factory"
            ? MinioClients.Create(stub.Endpoint, "offline-access", "offline-secret")
            : new MinioClient().WithEndpoint(new Uri(stub.Endpoint))
                .WithCredentials("offline-access", "offline-secret").WithRegion("us-east-1").WithSSL(false).Build();
        for (var index = 0; index < 5; index++)
            if (!await IsPrivateAsync(client, mode, deadline.Token))
                throw new InvalidOperationException("Synthetic private policy check failed.");
        Collect();
        var dynamicBefore = DynamicAssemblyCount();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var privateBefore = process.PrivateMemorySize64;
        var managedBefore = GC.GetTotalMemory(false);
        var clock = Stopwatch.StartNew();
        for (var index = 0; index < iterations; index++)
            if (!await IsPrivateAsync(client, mode, deadline.Token))
                throw new InvalidOperationException("Synthetic private policy check failed.");
        Collect();
        process.Refresh();
        var result = new
        {
            mode, iterations, actualSdkVersion = typeof(MinioClient).Assembly.GetName().Version?.ToString(),
            runtimeVersion = Environment.Version.ToString(), loopbackOnly = true,
            requests = stub.RequestCount, requestsWithSigV4Authorization = stub.SignedRequestCount,
            dynamicAssembliesBefore = dynamicBefore, dynamicAssembliesAfter = DynamicAssemblyCount(),
            dynamicAssemblyGrowth = DynamicAssemblyCount() - dynamicBefore,
            managedBytesBefore = managedBefore, managedBytesAfter = GC.GetTotalMemory(false),
            privateBytesBefore = privateBefore, privateBytesAfter = process.PrivateMemorySize64,
            elapsedMilliseconds = clock.ElapsedMilliseconds
        };
        Console.WriteLine(JsonSerializer.Serialize(result));
        return 0;
    }

    private static async Task<bool> IsPrivateAsync(IMinioClient client, string mode, CancellationToken ct)
    {
        if (mode != "legacy") return await MinioClients.HasNoPolicyAsync(client, PolicyStub.Bucket, ct);
        // The baseline measures the old SDK parser against this fixed synthetic HTTP 404 only.
        try { return string.IsNullOrEmpty(await client.GetPolicyAsync(new GetPolicyArgs().WithBucket(PolicyStub.Bucket), ct)); }
        catch (MinioException error) when (error.Response?.Code == "NoSuchBucketPolicy") { return true; }
    }

    private static int DynamicAssemblyCount() => AppDomain.CurrentDomain.GetAssemblies().Count(assembly => assembly.IsDynamic);

    private static void Collect()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }
}
