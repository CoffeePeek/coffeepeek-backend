using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CoffeePeek.MediaService.Controllers;
using CoffeePeek.Shared.Auth.Constants;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Npgsql;
using SkiaSharp;

namespace CoffeePeek.MediaService.Tests;

public sealed class PrivateShopPhotoReviewHttpTests
{
    // These are disposable Actions-only loopback identities, never deployed.
    const string Common="Host=127.0.0.1;Port=5432;Database=photo_review_fixture;Pooling=false;Timeout=5";
    const string Reviewer=Common+";Username=fixture_review_http;Password=fixture-review-only";
    const string Seeder=Common+";Username=postgres;Password=synthetic-media-test-only";
    public static bool UseFixture => Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true" &&
        Environment.GetEnvironmentVariable("PRIVATE_REVIEW_HTTP_FIXTURE")=="1";

    public sealed class FixtureAuth(IOptionsMonitor<AuthenticationSchemeOptions> opt,ILoggerFactory log,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opt,log,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role=Request.Headers["X-Fixture-Role"].ToString();
            if (role!=RoleConsts.Admin && role!=RoleConsts.Moderator) return Task.FromResult(AuthenticateResult.NoResult());
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.Role,role)},Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal,Scheme.Name)));
        }
    }

    static async Task<WebApplication> Start(string env,bool enabled,CancellationToken ct)
    {
        var b=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName=env});
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Configuration.AddInMemoryCollection(new Dictionary<string,string?>{
            ["PhotoImportReview:Enabled"]=enabled.ToString(),["ConnectionStrings:PhotoImportReview"]=Reviewer});
        b.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions,FixtureAuth>("test",null);
        b.Services.AddAuthorization();
        b.Services.AddControllers().AddApplicationPart(typeof(PrivateShopPhotoReviewController).Assembly);
        var app=b.Build();
        app.UseAuthentication(); app.UseAuthorization(); app.MapControllers(); await app.StartAsync(ct);
        return app;
    }

    [Theory, InlineData("Production",true), InlineData("Staging",false)]
    public async Task Private_routes_remain_off(string env,bool enabled)
    {
        var ct=TestContext.Current.CancellationToken;
        await using var app=await Start(env,enabled,ct);
        using var c=new HttpClient{BaseAddress=new Uri(app.Urls.Single())};
        c.DefaultRequestHeaders.Add("X-Fixture-Role",RoleConsts.Admin);
        var path="/api/photos/private-review/"+Guid.NewGuid()+"/fixture";
        Assert.Equal(HttpStatusCode.NotFound,(await c.GetAsync(path+"/capability",ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await c.GetAsync(path+"/1",ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await c.PostAsync(path,null,ct)).StatusCode);
    }

    [Fact(SkipUnless=nameof(UseFixture),Skip="Requires the isolated Actions PostgreSQL fixture")]
    public async Task Grant_bound_triple_roundtrips_only_in_private_admin_staging()
    {
        var ct=TestContext.Current.CancellationToken;
        await using var app=await Start("Staging",true,ct);
        using var c=new HttpClient{BaseAddress=new Uri(app.Urls.Single())};
        var shop=Guid.NewGuid();
        var batch=Guid.NewGuid().ToString("N"); var path=$"/api/photos/private-review/{shop}/{batch}";
        Assert.Equal(HttpStatusCode.Unauthorized,(await c.GetAsync(path+"/capability",ct)).StatusCode);
        c.DefaultRequestHeaders.Add("X-Fixture-Role",RoleConsts.Moderator);
        Assert.Equal(HttpStatusCode.Forbidden,(await c.GetAsync(path+"/1",ct)).StatusCode);
        c.DefaultRequestHeaders.Remove("X-Fixture-Role"); c.DefaultRequestHeaders.Add("X-Fixture-Role",RoleConsts.Admin);
        c.DefaultRequestHeaders.Add("X-CoffeePeek-Photo-Review","1");
        Assert.Equal(HttpStatusCode.OK,(await c.GetAsync(path+"/capability",ct)).StatusCode);
        var bytes=new[]{SKColors.Blue,SKColors.Gold,SKColors.Brown}.Select(color=>{
            using var bm=new SKBitmap(32,16); bm.Erase(color);
            using var png=bm.Encode(SKEncodedImageFormat.Png,100); return png.ToArray();
        }).ToArray();
        async Task<HttpStatusCode> Stage(byte[][] files){
            using var form=new MultipartFormDataContent();
            foreach(var file in files) form.Add(new ByteArrayContent(file),"files","test.png");
            using var response=await c.PostAsync(path,form,ct); return response.StatusCode;
        }
        Assert.Equal(HttpStatusCode.NotFound,await Stage(bytes));
        await using var db=new NpgsqlConnection(Seeder); await db.OpenAsync(ct);
        for(short i=1;i<=3;i++){
            await using var add=new NpgsqlCommand("""
                WITH receipt AS (INSERT INTO media_import_staging.receipts
                (asset_id,shop_id,batch_id,position,content_sha256,expires_at)
                VALUES (gen_random_uuid(),@s,@b,@p,encode(sha256(@img),'hex'),statement_timestamp()+interval '1 hour')
                RETURNING asset_id) INSERT INTO media_import_staging.private_review_grants
                SELECT asset_id,'synthetic-only','fixture-revision' FROM receipt
                """,db);
            add.Parameters.AddWithValue("s",shop);add.Parameters.AddWithValue("b",batch);
            add.Parameters.AddWithValue("p",i);add.Parameters.AddWithValue("img",bytes[i-1]);
            await add.ExecuteNonQueryAsync(ct);
        }
        Assert.Equal(HttpStatusCode.NotFound,await Stage([bytes[0],bytes[1],bytes[1]]));
        Assert.Equal(HttpStatusCode.BadRequest,await Stage([bytes[0],bytes[1],"not a photo"u8.ToArray()]));
        Assert.Equal(HttpStatusCode.NotFound,(await c.GetAsync(path+"/1",ct)).StatusCode);
        for(int replay=0;replay<2;replay++) Assert.Equal(HttpStatusCode.OK,await Stage([bytes[2],bytes[0],bytes[1]]));
        for(int i=1;i<=3;i++){
            using var res=await c.GetAsync(path+"/"+i,ct);
            Assert.Equal(HttpStatusCode.OK,res.StatusCode);
            Assert.True(res.Headers.CacheControl?.NoStore);
            Assert.Equal("image/png",res.Content.Headers.ContentType?.MediaType);
            Assert.Equal(bytes[i-1],await res.Content.ReadAsByteArrayAsync(ct));
        }
        Assert.Equal(HttpStatusCode.NotFound,(await c.GetAsync(path.Replace(shop.ToString(),Guid.NewGuid().ToString())+"/1",ct)).StatusCode);
        await using var revoke=new NpgsqlCommand("update media_import_staging.receipts set revoked_at=now() where shop_id=@s and batch_id=@b and position=1",db);
        revoke.Parameters.AddWithValue("s",shop);revoke.Parameters.AddWithValue("b",batch);
        Assert.Equal(1,await revoke.ExecuteNonQueryAsync(ct));
        for(int i=1;i<=3;i++) Assert.Equal(HttpStatusCode.NotFound,(await c.GetAsync(path+"/"+i,ct)).StatusCode);
    }
}
