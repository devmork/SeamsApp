using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Resend;
using SeamsApp.Data;
using SeamsApp.Models;
using SeamsApp.Seeders;
using SeamsApp.Utilities;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
{
    options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

builder.Services.AddEndpointsApiExplorer();

builder.Services.Scan(scan => scan
    .FromAssemblyOf<Program>()
    .AddClasses(classes => classes.Where(type => type.Name.EndsWith("Service")))
        .AsImplementedInterfaces()
        .WithScopedLifetime());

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
        // CREDENTIALS: bearer auth uses the Authorization header, which is
        // not a "credential" in the CORS sense.  This used to be
        // .AllowCredentials(); it has been removed for the cutover.
        policy.AllowAnyHeader().AllowAnyMethod();
    });
});

// Bearer access tokens are the only authentication scheme. Loading JwtOptions
// eagerly fails startup when Jwt:Issuer/Jwt:Audience are absent or Jwt:Key is
// missing/shorter than 32 bytes, so a misconfigured deploy cannot issue
// forgeable tokens.
var jwtOptions = JwtOptions.Load(builder.Configuration);
builder.Services.AddSingleton(jwtOptions);

// IdentityCore (not AddIdentity) so no cookie authentication scheme is
// registered: UserManager/SignInManager resolve against the EF stores, but
// nothing authenticates from a cookie. Sign-in uses the check-only
// SignInManager.CheckPasswordSignInAsync, so no cookie session is issued.
builder.Services.AddIdentityCore<User>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireDigit = true;
    // Lockout protects password sign-in against brute-force.
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
})
    .AddRoles<IdentityRole<int>>()
    .AddEntityFrameworkStores<SeamsDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
    .AddJwtBearer(options =>
    {
        // Inbound mapping resolves the short token claims (sub, email, role) to
        // the claim types the existing [Authorize(Roles = ...)] attributes and
        // ClaimsUtility helpers read (NameIdentifier, Role, Email).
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
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                // Defensive fallback: if inbound mapping ever stops translating a
                // short claim, copy it onto the long claim type the codebase reads.
                if (context.Principal?.Identity is not ClaimsIdentity identity)
                {
                    context.Fail("The access token has no usable identity.");
                    return;
                }

                foreach (var (longType, shortType) in new[]
                {
                    (ClaimTypes.NameIdentifier, "sub"),
                    (ClaimTypes.Role, "role"),
                    (ClaimTypes.Email, "email")
                })
                {
                    if (identity.FindFirst(longType) == null
                        && identity.FindFirst(shortType)?.Value is { } value)
                    {
                        identity.AddClaim(new Claim(longType, value));
                    }
                }

                var userIdClaim = identity.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!int.TryParse(userIdClaim, out var userId))
                {
                    context.Fail("The access token has no valid account identifier.");
                    return;
                }

                var userManager = context.HttpContext.RequestServices
                    .GetRequiredService<UserManager<User>>();
                var user = await userManager.FindByIdAsync(userId.ToString());
                if (user is null || user.IsActive != 1)
                {
                    context.Fail("The account no longer exists or is inactive.");
                    return;
                }

                // The database is authoritative for authorization. A valid account
                // must have exactly one of the four application roles; malformed
                // role state is an authentication failure, not an unprivileged user.
                var databaseRoles = (await userManager.GetRolesAsync(user)).ToList();
                var validRoles = new HashSet<string>(
                    new[]
                    {
                        Roles.SuperAdmin,
                        Roles.DepartmentAdmin,
                        Roles.DepartmentOfficer,
                        Roles.Student
                    },
                    StringComparer.Ordinal);
                if (databaseRoles.Count != 1 || !validRoles.Contains(databaseRoles[0]))
                {
                    context.Fail("The account has an invalid role assignment.");
                    return;
                }

                // Replace all token role claims so a role change takes effect immediately.
                foreach (var claim in identity.FindAll(ClaimTypes.Role).ToList())
                    identity.RemoveClaim(claim);
                foreach (var claim in identity.FindAll("role").ToList())
                    identity.RemoveClaim(claim);

                identity.AddClaim(new Claim(ClaimTypes.Role, databaseRoles[0]));
            }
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

    // Bearer security definition so callers can try a token in the Swagger UI.
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Enter a JWT access token obtained from sign-in."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] { }
        }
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

app.UseSwagger();
app.UseSwaggerUI();
app.UseHttpsRedirection();
app.UseCors("FrontendPolicy");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

// Exposes the auto-generated Program class publicly so integration tests can use
// WebApplicationFactory<Program>. No runtime behavior change.
public partial class Program { }
