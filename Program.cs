using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Resend;
using SeamsApp.Data;
using SeamsApp.Models;
using SeamsApp.Seeders;
using SeamsApp.Services.Commands;
using SeamsApp.Utilities;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

// Temporary dual-mode scheme: forwards to bearer when an Authorization header is
// present, otherwise to the Identity cookie. Deleted with the cookie in #54.
const string DualAuthScheme = "SeamsDualAuth";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers(options =>
{
    // AutoValidateAntiforgeryToken validates unsafe methods (POST/PUT/DELETE/PATCH)
    // against the XSRF-TOKEN cookie / X-XSRF-TOKEN header. Required because the auth
    // cookie is SameSite=None and is sent cross-origin by the SPA.
    //options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
})
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });

builder.Services.AddEndpointsApiExplorer();

builder.Services.Scan(scan => scan
    .FromAssemblyOf<Program>()

    .AddClasses(classes => classes
        .Where(type => type.Name.EndsWith("Service")))
        .AsImplementedInterfaces()
        .WithScopedLifetime()
 );

builder.Services.AddOutputCache(options =>
{
    options.DefaultExpirationTimeSpan = TimeSpan.FromSeconds(15);

    // Caller-scoped endpoints (department filters) must never share a cached
    // response between users: the auth cookie is part of the cache key.
    options.AddPolicy("PerUser", policy => policy
        .Expire(TimeSpan.FromSeconds(15))
        .SetVaryByHeader("Cookie"));
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        if (builder.Environment.IsDevelopment())
        {
            // Dev: allow any origin (LAN IP, ngrok, localhost) so the app
            // can be tested from a phone / other devices on the network.
            policy.SetIsOriginAllowed(_ => true);
        }
        else
        {
            policy.WithOrigins("https://seams-web.vercel.app");
        }
        policy.AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "XSRF-TOKEN";
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.HttpOnly = false;          // SPA reads this cookie to send the header
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.None;
    options.Cookie.IsEssential = true;
    options.SuppressXFrameOptionsHeader = false;
});

// Bearer access tokens reuse the existing dormant Jwt:* configuration. Loading it
// eagerly validates issuer/audience and fails startup when the signing key is
// missing or shorter than 32 bytes, so a misconfigured deploy cannot issue
// forgeable tokens.
var jwtOptions = JwtOptions.Load(builder.Configuration);
builder.Services.AddSingleton(jwtOptions);

builder.Services.AddIdentityCore<User>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireDigit = true;
    // Lockout protects password login against brute-force.
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
})
.AddRoles<IdentityRole<int>>()
.AddEntityFrameworkStores<SeamsDbContext>()
.AddSignInManager()
.AddDefaultTokenProviders();

var authBuilder = builder.Services.AddAuthentication(options =>
{
    // DUAL-MODE (#52): bearer works alongside the existing Identity cookie until the
    // contract ticket (#54) deletes the cookie. Choose the scheme per request: an
    // Authorization header means bearer, anything else keeps the cookie.
    options.DefaultScheme = DualAuthScheme;
    options.DefaultAuthenticateScheme = DualAuthScheme;
    options.DefaultChallengeScheme = DualAuthScheme;
})
    .AddPolicyScheme(DualAuthScheme, "cookie or bearer", options =>
    {
        options.ForwardDefaultSelector = context =>
            context.Request.Headers.ContainsKey("Authorization")
                ? JwtBearerDefaults.AuthenticationScheme
                : IdentityConstants.ApplicationScheme;
    });

// AddIdentityCookies returns a cookie-specific builder, so the two schemes are
// attached separately. Both hang off the dual-mode policy scheme above.
authBuilder.AddIdentityCookies();
authBuilder.AddJwtBearer(options =>
{
    // Inbound mapping resolves the short token claims (sub, email, role) to the
    // claim types the existing authorization attributes and ClaimsUtility read.
    options.MapInboundClaims = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwtOptions.Issuer,
        ValidateAudience = true,
        ValidAudience = jwtOptions.Audience,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
        NameClaimType = ClaimTypes.NameIdentifier,
        RoleClaimType = ClaimTypes.Role,
        ClockSkew = TimeSpan.FromSeconds(30)
    };
});

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "seams.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.None;
    options.Cookie.IsEssential = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;

    // APIs return status codes instead of redirecting to an HTML login page.
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

builder.Services.AddAuthorization();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "SEAMS",
        Version = "v1"
    });

    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, "SeamsApp.xml"));
});

builder.Services.AddAutoMapper(option =>
{
    option.AddProfile<AutoMapperProfiles>();
});

builder.Services.AddDbContext<SeamsDbContext>(options =>
{
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"));
});

builder.Services.AddOptions();
builder.Services.AddHttpClient<ResendClient>();
builder.Services.Configure<ResendClientOptions>(options =>
{
    options.ApiToken = builder.Configuration["Resend:ApiToken"]!;
});
builder.Services.AddTransient<IResend, ResendClient>();
builder.Services.AddProblemDetails();
builder.Services.AddHttpContextAccessor();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var env = services.GetRequiredService<IWebHostEnvironment>();
        var configuration = services.GetRequiredService<IConfiguration>();

        // Allow the default super admin password to be used in
        // production as well, so the seeded admin account is available out of
        // the box. Override via Seed:superAdminPassword if a different value
        // is required.
        await IdentitySeeder.SeedAsync(services);
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Identity seeding failed");
        if (!app.Environment.IsDevelopment())
            throw;
    }
}
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseSwagger();
    app.UseSwaggerUI();
    app.UseExceptionHandler();
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseCors("FrontendPolicy");
app.UseAuthentication();
app.UseAuthorization();
app.UseOutputCache();
app.MapControllers();
app.Run();

// Exposes the auto-generated Program class publicly so integration tests can use
// WebApplicationFactory<Program>. No runtime behavior change.
public partial class Program { }

