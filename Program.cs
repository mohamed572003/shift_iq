using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using ShiftIQ.API.Data;
using ShiftIQ.API.Services;
using System.Security.Claims;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection")
    ));

// Employee Service
builder.Services.AddScoped<EmployeeService>();

// Company Attendance Rules
builder.Services.AddScoped<AttendanceRulesService>();

// Attendance Points Service
builder.Services.AddScoped<AttendancePointsService>();
builder.Services.AddScoped<AttendanceStreakService>();
builder.Services.AddScoped<AttendancePointsService>();
builder.Services.AddScoped<AttendanceStreakService>();
builder.Services.AddScoped<AttendanceAbsenceService>();
builder.Services.AddHostedService<AttendancePointsBackgroundService>();

// OpenAPI with JWT Bearer support
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Components ??= new OpenApiComponents();

        document.Components.SecuritySchemes ??=
            new Dictionary<string, IOpenApiSecurityScheme>();

        document.Components.SecuritySchemes["Bearer"] =
            new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Enter your JWT token."
            };

        return Task.CompletedTask;
    });

    options.AddOperationTransformer((operation, context, cancellationToken) =>
    {
        var metadata = context.Description
            .ActionDescriptor.EndpointMetadata;

        if (metadata.OfType<IAuthorizeData>().Any() &&
            !metadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security ??=
                new List<OpenApiSecurityRequirement>();

            operation.Security.Add(
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(
                        "Bearer", context.Document)] = new List<string>()
                });
        }

        return Task.CompletedTask;
    });
});

builder.Services.AddControllers();

// JWT Settings
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("JWT Key is missing.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException("JWT Issuer is missing.");

var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException("JWT Audience is missing.");

// JWT Authentication
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,

            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,

            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey)
            ),

            ClockSkew = TimeSpan.Zero
        };

        // Validate current user permissions against the database
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var principal = context.Principal;

                var userIdClaim =
                    principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? principal?.FindFirst("sub")?.Value;

                var roleIdClaim =
                    principal?.FindFirst("roleId")?.Value;

                var companyIdClaim =
                    principal?.FindFirst("companyId")?.Value;

                var roleNameClaim =
                    principal?.FindFirst(ClaimTypes.Role)?.Value;

                if (!int.TryParse(userIdClaim, out var userId) ||
                    !int.TryParse(roleIdClaim, out var roleId) ||
                    !int.TryParse(companyIdClaim, out var companyId))
                {
                    context.Fail("Invalid token claims.");
                    return;
                }

                var db = context.HttpContext.RequestServices
                    .GetRequiredService<AppDbContext>();

                var user = await db.Users
                    .AsNoTracking()
                    .Include(u => u.Role)
                    .FirstOrDefaultAsync(
                        u => u.UserId == userId,
                        context.HttpContext.RequestAborted
                    );

                if (user == null)
                {
                    context.Fail("User no longer exists.");
                    return;
                }

                if (!string.Equals(
                    user.Status,
                    "Active",
                    StringComparison.OrdinalIgnoreCase))
                {
                    context.Fail("Account is inactive.");
                    return;
                }

                if (user.Role?.Name != "Admin" &&
                    !await db.Companies.AnyAsync(c =>
                        c.CompanyId == user.CompanyId &&
                        c.Status == "Active",
                        context.HttpContext.RequestAborted))
                {
                    context.Fail("Company is inactive.");
                    return;
                }

                if (user.RoleId != roleId ||
                    user.CompanyId != companyId ||
                    user.Role == null ||
                    !string.Equals(
                        user.Role.Name,
                        roleNameClaim,
                        StringComparison.Ordinal))
                {
                    context.Fail(
                        "User permissions have changed. Please log in again."
                    );

                    return;
                }
            }
        };
    });

// Authorization
builder.Services.AddAuthorization();

var app = builder.Build();

// Swagger
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint(
            "/openapi/v1.json",
            "ShiftIQ API v1"
        );
    });
}

app.UseHttpsRedirection();

// Authentication must come before Authorization
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Default WeatherForecast Endpoint
var summaries = new[]
{
    "Freezing", "Bracing", "Chilly", "Cool", "Mild",
    "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapGet("/weatherforecast", () =>
{
    var forecast = Enumerable.Range(1, 5).Select(index =>
        new WeatherForecast(
            DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
            Random.Shared.Next(-20, 55),
            summaries[Random.Shared.Next(summaries.Length)]
        ))
        .ToArray();

    return forecast;
})
.WithName("GetWeatherForecast");

app.Run();

record WeatherForecast(
    DateOnly Date,
    int TemperatureC,
    string? Summary)
{
    public int TemperatureF =>
        32 + (int)(TemperatureC / 0.5556);
}