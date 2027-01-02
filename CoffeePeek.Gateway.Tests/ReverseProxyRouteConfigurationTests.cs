using System.Text.Json;
using CoffeePeek.Gateway.Extensions;
using CoffeePeek.Shared.Auth.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;

namespace CoffeePeek.Gateway.Tests;

public class ReverseProxyRouteConfigurationTests
{
    [Fact]
    public void FavoriteCollectionsAllowAnonymousSingleReadsButRequireIdentityForListsAndWrites()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var read = routes.GetProperty("shops-favorite-collection-read-route");
        read.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/favorite-collections/{id:guid}");
        read.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(v => v.GetString()).Should().Equal("GET");
        read.GetProperty("AuthorizationPolicy").GetString().Should().Be("Anonymous");
        read.GetProperty("RateLimiterPolicy").GetString().Should().Be("global");
        var owner = routes.GetProperty("shops-favorite-collections-owner-route");
        owner.GetProperty("AuthorizationPolicy").GetString().Should().Be("Authenticated");
        owner.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(v => v.GetString()).Should().Equal("GET", "POST", "DELETE");
        var library = routes.GetProperty("shops-saved-collections-owner-route");
        library.GetProperty("AuthorizationPolicy").GetString().Should().Be("Authenticated");
        library.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(v => v.GetString()).Should().Equal("GET", "POST", "PUT", "DELETE");
        var cover = routes.GetProperty("shops-favorite-collection-cover-route");
        cover.GetProperty("AuthorizationPolicy").GetString().Should().Be("Anonymous");
        cover.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(v => v.GetString()).Should().Equal("GET");
    }

    [Fact]
    public void WantToTryList_RequiresIdentityAndTargetsShops()
    {
        using var document = LoadGatewayAppsettings();
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("shops-want-to-try-route");
        route.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("Authenticated");
        route.GetProperty("RateLimiterPolicy").GetString().Should().Be("global");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/want-to-try/{**remainder}");
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(v => v.GetString()).Should().Equal("GET", "PUT", "DELETE");
    }

    [Fact]
    public void ProfileFollowWritesRequireIdentityAndPublicProfileReadsUseOwningServices()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var follow = routes.GetProperty("account-profile-follow-route");
        follow.GetProperty("ClusterId").GetString().Should().Be("account-cluster");
        follow.GetProperty("AuthorizationPolicy").GetString().Should().Be("Authenticated");
        follow.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/Users/{slug}/follow");
        follow.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(x => x.GetString()).Should().Equal("PUT", "DELETE");

        foreach (var (id, cluster, path) in new[]
                 {
                     ("account-profile-followers-route", "account-cluster", "/api/Users/{slug}/followers"),
                     ("account-profile-following-route", "account-cluster", "/api/Users/{slug}/following"),
                     ("account-activity-leaderboard-route", "account-cluster", "/api/v1/activity-leaderboard"),
                     ("shops-public-profile-route", "shops-cluster", "/api/v1/profiles/{**remainder}")
                 })
        {
            var route = routes.GetProperty(id);
            route.GetProperty("ClusterId").GetString().Should().Be(cluster);
            route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
            route.GetProperty("Match").GetProperty("Methods").EnumerateArray()
                .Select(x => x.GetString()).Should().Equal("GET");
            route.GetProperty("RateLimiterPolicy").GetString().Should().Be("global");
            route.TryGetProperty("AuthorizationPolicy", out _).Should().BeFalse();
            route.TryGetProperty("Transforms", out _).Should().BeFalse();
        }
    }

    [Fact]
    public void SupportRoutes_ArePublicAndSubmissionIsRateLimited()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        foreach (var (id, path, method, policy) in new[]
        {
            ("account-support-page-route", "/support", "GET", "global"),
            ("account-support-contact-route", "/api/support/contact", "GET", "global"),
            ("account-support-submit-route", "/api/support/requests", "POST", "support-submission")
        })
        {
            var route = routes.GetProperty(id);
            route.GetProperty("ClusterId").GetString().Should().Be("account-cluster");
            route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
            route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(x => x.GetString()).Should().Equal(method);
            route.GetProperty("RateLimiterPolicy").GetString().Should().Be(policy);
            route.TryGetProperty("AuthorizationPolicy", out _).Should().BeFalse();
        }
    }

    [Fact]
    public void FeedRouteIsAnonymousAndTargetsShopsWithoutPathRewrite()
    {
        using var document = LoadGatewayAppsettings();
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("shops-feed-route");
        route.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/feed");
        route.TryGetProperty("AuthorizationPolicy", out _).Should().BeFalse();
        route.TryGetProperty("Transforms", out _).Should().BeFalse();
    }

    [Fact]
    public void CheckInReportRoutes_UseShopsWithRequiredAuthAndSubmissionLimiter()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var admin = routes.GetProperty("shops-admin-check-in-reports-route");
        admin.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        admin.GetProperty("AuthorizationPolicy").GetString().Should().Be("Admin");
        admin.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/admin/check-in-reports/{**remainder}");
        var submission = routes.GetProperty("shops-check-in-report-submission-route");
        submission.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        submission.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/check-ins/{id:guid}/reports");
        submission.GetProperty("AuthorizationPolicy").GetString().Should().Be("Authenticated");
        submission.GetProperty("RateLimiterPolicy").GetString().Should().Be("moderation-submission");
        submission.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(x => x.GetString()).Should().Equal("POST");
        var ids = routes.EnumerateObject().Select(x => x.Name).ToList();
        ids.IndexOf("shops-admin-check-in-reports-route").Should().BeLessThan(ids.IndexOf("account-admin-route"));
    }

    [Fact]
    public void AppReleaseAutomationRoutes_AreLimitedToPublishingWorkflowRequests()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");

        routes.TryGetProperty("shops-admin-v1-app-downloads-automation-route", out var route)
            .Should().BeTrue();
        route.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("AppReleaseAutomationPolicy");
        route.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/admin/v1/app-downloads/android/releases");
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(method => method.GetString())
            .Should().Equal("GET", "POST");

        var configRoute = routes.GetProperty("shops-admin-v1-app-downloads-automation-config-route");
        configRoute.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        configRoute.GetProperty("AuthorizationPolicy").GetString().Should().Be("AppReleaseAutomationPolicy");
        configRoute.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/admin/v1/app-downloads");
        configRoute.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(method => method.GetString())
            .Should().Equal("GET");

        var versionRoute = routes.GetProperty("shops-admin-v1-app-downloads-automation-version-route");
        versionRoute.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        versionRoute.GetProperty("AuthorizationPolicy").GetString().Should().Be("AppReleaseAutomationPolicy");
        versionRoute.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/admin/v1/app-downloads/android/version");
        versionRoute.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(method => method.GetString())
            .Should().Equal("PUT");

        var publishRoute = routes.GetProperty("shops-admin-v1-app-downloads-automation-publish-route");
        publishRoute.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        publishRoute.GetProperty("AuthorizationPolicy").GetString().Should().Be("AppReleaseAutomationPolicy");
        publishRoute.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/admin/v1/app-downloads/android/releases/{id:guid}/publish");
        publishRoute.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(method => method.GetString()).Should().Equal("POST");

        routes.EnumerateObject()
            .Where(candidate => candidate.Value.TryGetProperty("AuthorizationPolicy", out var policy)
                                && policy.GetString() == "AppReleaseAutomationPolicy")
            .Select(candidate => candidate.Name).Should().BeEquivalentTo(new[]
            {
                "shops-admin-v1-app-downloads-automation-route",
                "shops-admin-v1-app-downloads-automation-publish-route",
                "shops-admin-v1-app-downloads-automation-config-route",
                "shops-admin-v1-app-downloads-automation-version-route"
            });
        RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, "shops-admin-v1-app-downloads-automation-publish-route"))
            .Should().BeLessThan(RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, "shops-admin-v1-app-downloads-route")));

        routes.GetProperty("shops-admin-v1-app-downloads-route")
            .GetProperty("AuthorizationPolicy").GetString().Should().Be("Admin");
    }

    [Fact]
    public void AppVersionRoute_IsAnonymousAndTargetsShopsCluster()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");

        routes.TryGetProperty("shops-app-version-v1-route", out var route).Should().BeTrue();
        route.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/app-version");
        route.GetProperty("RateLimiterPolicy").GetString().Should().Be("global");

        // Outdated clients must reach the update policy before they can log in.
        route.TryGetProperty("AuthorizationPolicy", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("shops-admin-cities-route", "/api/admin/cities/{**remainder}")]
    [InlineData("shops-admin-equipments-route", "/api/admin/equipments/{**remainder}")]
    [InlineData("shops-admin-beans-route", "/api/admin/beans/{**remainder}")]
    [InlineData("shops-admin-roasters-route", "/api/admin/roasters/{**remainder}")]
    [InlineData("shops-admin-brew-methods-route", "/api/admin/brew-methods/{**remainder}")]
    [InlineData("shops-admin-coffee-zones-route", "/api/admin/coffee-zones/{**remainder}")]
    public void AdminCatalogCrudRoutes_TargetShopsService(string routeId, string path)
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");

        routes.TryGetProperty(routeId, out var route).Should().BeTrue();
        route.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("Moderator");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
    }

    [Fact]
    public void AccountAdminCatchAll_RemainsAfterShopsAdminCatalogRoutes()
    {
        using var document = LoadGatewayAppsettings();
        var routeIds = document.RootElement
            .GetProperty("ReverseProxy")
            .GetProperty("Routes")
            .EnumerateObject()
            .Select(route => route.Name)
            .ToList();

        var accountAdminIndex = routeIds.IndexOf("account-admin-route");
        accountAdminIndex.Should().BeGreaterThan(-1);

        foreach (var shopsCatalogRoute in new[]
        {
            "shops-admin-cities-route",
            "shops-admin-equipments-route",
            "shops-admin-beans-route",
            "shops-admin-roasters-route",
            "shops-admin-brew-methods-route",
            "shops-admin-coffee-zones-route"
        })
        {
            routeIds.IndexOf(shopsCatalogRoute).Should().BeLessThan(accountAdminIndex);
        }
    }

    [Theory]
    [InlineData("shops-admin-stats-route", "shops-cluster", "/api/admin/stats/shops/{**remainder}")]
    [InlineData("moderation-admin-stats-route", "moderation-cluster", "/api/admin/stats/moderation/{**remainder}")]
    [InlineData("account-admin-stats-route", "account-cluster", "/api/admin/stats/{**remainder}")]
    [InlineData("account-admin-users-list-route", "account-cluster", "/api/admin/users")]
    [InlineData("account-admin-users-stats-route", "account-cluster", "/api/admin/users/stats")]
    public void DashboardReadRoutes_TargetOwningServiceWithModeratorPolicyBeforeAccountCatchAll(
        string routeId,
        string clusterId,
        string path)
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");

        routes.TryGetProperty(routeId, out var route).Should().BeTrue();
        route.GetProperty("ClusterId").GetString().Should().Be(clusterId);
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("Moderator");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(method => method.GetString()).Should().Equal("GET");

        routes.GetProperty("account-admin-route").GetProperty("AuthorizationPolicy").GetString().Should().Be("Admin");
        RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, routeId)).Should()
            .BeLessThan(RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, "account-admin-route")));

        var routeIds = routes.EnumerateObject().Select(r => r.Name).ToList();
        routeIds.IndexOf(routeId).Should().BeLessThan(routeIds.IndexOf("account-admin-route"));
    }

    [Fact]
    public void ModerationRoastersRoute_TargetsModerationClusterWithSubmissionRateLimit()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");

        routes.TryGetProperty("moderation-ModerationRoasters-route", out var route).Should().BeTrue();
        route.GetProperty("ClusterId").GetString().Should().Be("moderation-cluster");
        route.GetProperty("RateLimiterPolicy").GetString().Should().Be("moderation-submission");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/ModerationRoasters/{**remainder}");
    }

    [Fact]
    public void PublicRoastersRoute_TargetsShopsCluster()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");

        routes.TryGetProperty("shops-Roasters-route", out var route).Should().BeTrue();
        route.GetProperty("ClusterId").GetString().Should().Be("shops-cluster");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/roasters/{**remainder}");
    }

    [Theory]
    [InlineData("account-deletion-confirm-route", "/api/Users/me/deletion-confirmation", "POST", false)]
    [InlineData("account-deletion-status-route", "/api/Users/me/deletion-request", "GET", true)]
    [InlineData("account-deletion-cancel-route", "/api/Users/me/deletion-request", "DELETE", false)]
    [InlineData("account-deletion-request-route", "/api/Users/me", "DELETE", true)]
    public void AccountDeletionRoutes_AreMethodSpecificRateLimitedAndPreserveAuth(
        string routeId,
        string path,
        string method,
        bool requiresAuthentication)
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var route = routes.GetProperty(routeId);

        route.GetProperty("ClusterId").GetString().Should().Be("account-cluster");
        route.GetProperty("RateLimiterPolicy").GetString().Should().Be("account-deletion");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(value => value.GetString())
            .Should().Equal(method);

        route.TryGetProperty("AuthorizationPolicy", out var authorizationPolicy)
            .Should().Be(requiresAuthentication);
        if (requiresAuthentication)
            authorizationPolicy.GetString().Should().Be("Authenticated");
    }

    [Fact]
    public void AccountDeletionRoutes_PrecedeUsersCatchAll()
    {
        using var document = LoadGatewayAppsettings();
        var routeIds = document.RootElement
            .GetProperty("ReverseProxy")
            .GetProperty("Routes")
            .EnumerateObject()
            .Select(route => route.Name)
            .ToList();
        var usersCatchAllIndex = routeIds.IndexOf("account-Users-route");

        routeIds.IndexOf("account-deletion-confirm-route").Should().BeLessThan(usersCatchAllIndex);
        routeIds.IndexOf("account-deletion-status-route").Should().BeLessThan(usersCatchAllIndex);
        routeIds.IndexOf("account-deletion-cancel-route").Should().BeLessThan(usersCatchAllIndex);
        routeIds.IndexOf("account-deletion-request-route").Should().BeLessThan(usersCatchAllIndex);
    }

    [Theory]
    [InlineData("account-Users-by-slug-route", "/api/Users/by-slug/{slug}")]
    [InlineData("account-Users-public-profile-route", "/api/Users/{slug}")]
    public void PublicUserAddressRoutes_TargetAccountWithoutConsumingAuthRateLimit(string routeId, string path)
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");

        routes.TryGetProperty(routeId, out var route).Should().BeTrue();
        route.GetProperty("ClusterId").GetString().Should().Be("account-cluster");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
        route.GetProperty("RateLimiterPolicy").GetString().Should().Be("global");
        routes.GetProperty("account-Users-route").GetProperty("RateLimiterPolicy").GetString().Should().Be("auth-endpoints");

        // D-07: anonymous read, same as the existing GUID profile lookup on the Users catch-all.
        route.TryGetProperty("AuthorizationPolicy", out _).Should().BeFalse();

        var routeIds = routes.EnumerateObject().Select(r => r.Name).ToList();
        var usersCatchAllIndex = routeIds.IndexOf("account-Users-route");
        usersCatchAllIndex.Should().BeGreaterThan(-1);
        routeIds.IndexOf(routeId).Should().BeLessThan(usersCatchAllIndex);
    }

    [Theory]
    [InlineData("account-Users-register-route", "/api/Users")]
    [InlineData("account-Users-register-native-route", "/api/Users/native")]
    public void UserRegistrationRoutes_UseDedicatedRegistrationRateLimitAheadOfUsersCatchAll(string routeId, string path)
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var route = routes.GetProperty(routeId);
        route.GetProperty("ClusterId").GetString().Should().Be("account-cluster");
        route.GetProperty("RateLimiterPolicy").GetString().Should().Be("account-registration");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(x => x.GetString()).Should().Equal("POST");

        var routeIds = routes.EnumerateObject().Select(r => r.Name).ToList();
        routeIds.IndexOf(routeId).Should().BeLessThan(routeIds.IndexOf("account-Users-route"));
    }

    [Fact]
    public void EmailExistenceRoute_KeepsAuthRateLimitAheadOfGenericPublicProfileRoute()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var exists = routes.GetProperty("account-Users-exists-route");
        exists.GetProperty("RateLimiterPolicy").GetString().Should().Be("auth-endpoints");
        exists.GetProperty("ClusterId").GetString().Should().Be("account-cluster");
        exists.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(x => x.GetString()).Should().Equal("GET");
        RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, "account-Users-exists-route"))
            .Should().BeLessThan(RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, "account-Users-public-profile-route")));
    }

    [Fact]
    public void UserBySlugRoute_RemainsSpecificAndLegacyReviewRouteIsRemoved()
    {
        using var document = LoadGatewayAppsettings();
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        routes.TryGetProperty("shops-users-reviews-route", out _).Should().BeFalse();
        var bySlug = ParseRouteTemplate(routes, "account-Users-by-slug-route");
        var usersCatchAll = ParseRouteTemplate(routes, "account-Users-route");
        const string reviewsSlugPath = "/api/Users/by-slug/reviews";
        Matches(bySlug, reviewsSlugPath).Should().BeTrue();
        Matches(usersCatchAll, reviewsSlugPath).Should().BeTrue();
        RoutePrecedence.ComputeInbound(bySlug).Should().BeLessThan(RoutePrecedence.ComputeInbound(usersCatchAll));
        Matches(bySlug, "/api/Users/by-slug/ivan-petrov").Should().BeTrue();
        Matches(bySlug, "/api/v1/check-ins/mine").Should().BeFalse();
    }

    [Theory]
    [InlineData("account-user-profile-route", "account-cluster", "/api/admin/users/{id:guid}/profile", "account-admin-route")]
    [InlineData("shops-admin-public-address-by-id-route", "shops-cluster", "/api/admin/shops/{id:guid}/public-address", "shops-admin-route")]
    [InlineData("shops-admin-public-address-by-slug-route", "shops-cluster", "/api/admin/shops/by-slug/{slug}/public-address", "shops-admin-route")]
    public void AuditedIdentityReads_AreSpecificGetOnlyModeratorRoutes(string id, string cluster, string path, string catchAll)
    {
        using var doc = LoadGatewayAppsettings();
        var routes = doc.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var route = routes.GetProperty(id);
        route.GetProperty("ClusterId").GetString().Should().Be(cluster);
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("Moderator");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be(path);
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(m => m.GetString()).Should().Equal("GET");
        routes.GetProperty(catchAll).GetProperty("AuthorizationPolicy").GetString().Should().Be("Admin");
        Matches(ParseRouteTemplate(routes, id), path.Replace("{id:guid}", Guid.NewGuid().ToString()).Replace("{slug}", "alias"))
            .Should().BeTrue();
        RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, id)).Should()
            .BeLessThan(RoutePrecedence.ComputeInbound(ParseRouteTemplate(routes, catchAll)));
    }

    [Fact]
    public void IdentityReadPolicies_AllowModeratorAndAdminWhileMutationsStayAdminOnly()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JWTOptions:SecretKey"] = "test-only-secret-at-least-32-characters",
            ["JWTOptions:Issuer"] = "test",
            ["JWTOptions:Audience"] = "test",
            ["JWTOptions:AccessTokenLifetimeMinutes"] = "15",
            ["JWTOptions:RefreshTokenLifetimeDays"] = "30"
        });
        builder.Services.AddGatewayAuth(builder.Environment, builder.Configuration);
        using var provider = builder.Services.BuildServiceProvider();
        var policies = provider.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        policies.GetPolicy(RoleConsts.Moderator)!.Requirements.OfType<RolesAuthorizationRequirement>().Single()
            .AllowedRoles.Should().BeEquivalentTo(RoleConsts.Moderator, RoleConsts.Admin);
        policies.GetPolicy(RoleConsts.Admin)!.Requirements.OfType<RolesAuthorizationRequirement>().Single()
            .AllowedRoles.Should().Equal(RoleConsts.Admin);
    }

    private static RouteTemplate ParseRouteTemplate(JsonElement routes, string routeId)
    {
        var path = routes.GetProperty(routeId).GetProperty("Match").GetProperty("Path").GetString();
        path.Should().NotBeNullOrWhiteSpace();
        return TemplateParser.Parse(path!.TrimStart('/'));
    }

    private static bool Matches(RouteTemplate template, string path) =>
        new TemplateMatcher(template, new RouteValueDictionary())
            .TryMatch(new PathString(path), new RouteValueDictionary());

    private static JsonDocument LoadGatewayAppsettings()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "CoffeePeek.Gateway",
            "appsettings.json"));

        return JsonDocument.Parse(File.ReadAllText(path));
    }
}
