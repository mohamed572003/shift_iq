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

// Frontend integration mode
var frontendIntegrationEnabled =
    builder.Configuration.GetValue<bool>(
        "FrontendIntegration:Enabled");

// Database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection")
    ));

// Employee Service
builder.Services.AddScoped<EmployeeService>();

// Company Attendance Rules
builder.Services.AddScoped<AttendanceRulesService>();

// Attendance Points Services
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

builder.Services.AddScoped<ShiftService>();
builder.Services.AddScoped<ShiftAssignmentService>();
builder.Services.AddControllers(options =>
    options.Filters.Add<ShiftIQ.API.Controllers.ShiftScopeFilter>());

// Frontend CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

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
if (frontendIntegrationEnabled)
{
    app.UseExceptionHandler(errorApp =>
    {
        errorApp.Run(async context =>
        {
            context.Response.StatusCode = 500;

            await context.Response.WriteAsJsonAsync(new
            {
                errorCode = "INTERNAL_SERVER_ERROR",
                message = "An unexpected error occurred."
            });
        });
    });
}
// Frontend integration mode
// Restrict access to explicitly approved endpoints
if (frontendIntegrationEnabled)
{
    if (!app.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "Frontend integration mode is for development only.");
    }

    var allowedEndpoints = new HashSet<string>(
        StringComparer.OrdinalIgnoreCase)
    {
        "POST /api/auth/login",

        "GET /api/points/summary",
        "GET /api/points/transactions",
        "GET /api/points/streak",

        "GET /api/attendance/today",
        "POST /api/attendance/check-in",
        "POST /api/attendance/check-out",
        "GET /api/attendance/history",

        "GET /api/reports/attendance",
        "GET /api/reports/attendance/export",
        "GET /api/branches", "POST /api/branches",
        "GET /api/branches/{id}", "PUT /api/branches/{id}", "DELETE /api/branches/{id}",
        "GET /api/departments", "POST /api/departments",
        "GET /api/departments/{id}", "PUT /api/departments/{id}", "DELETE /api/departments/{id}",
        "GET /api/shifts", "POST /api/shifts",
        "GET /api/shifts/{id}", "PUT /api/shifts/{id}", "DELETE /api/shifts/{id}",
        "GET /api/shiftassignments", "POST /api/shiftassignments",
        "GET /api/shiftassignments/employee/{id}", "PUT /api/shiftassignments/{id}/end",

        "GET /api/companies",
        "POST /api/companies",
        "GET /api/companies/{id}",
        "PUT /api/companies/{id}",
        "PATCH /api/companies/{id}/status",
        "PATCH /api/companies/{id}/owner",
        "GET /api/companies/{id}/attendance-rules",
        "PUT /api/companies/{id}/attendance-rules",
        "GET /api/companies/{id}/audit-logs"
    };

    app.Use(async (context, next) =>
    {
        var path =
            context.Request.Path.Value ?? string.Empty;

        var method = context.Request.Method;

        // Allow CORS preflight only for approved endpoints
        if (HttpMethods.IsOptions(method))
        {
            method = context.Request.Headers[
                "Access-Control-Request-Method"
            ].ToString();
        }

        // Only positive integer path segments can match the {id} placeholders.
        var parts = path.Split('/');
        for (var i = 3; i < parts.Length; i++)
        {
            if (parts[i].Contains('{') || parts[i].Contains('}'))
            {
                parts[i] = "invalid";
            }
            else if (int.TryParse(parts[i], out var id) && id > 0)
            {
                parts[i] = "{id}";
            }
        }
        path = string.Join("/", parts);

        var endpoint = $"{method} {path}";

        if (!allowedEndpoints.Contains(endpoint))
        {
            context.Response.StatusCode =
                StatusCodes.Status404NotFound;

            await context.Response.WriteAsJsonAsync(new
            {
                message = "Endpoint is not available in integration mode.",
                errorCode = "ENDPOINT_NOT_AVAILABLE"
            });

            return;
        }

        await next();
    });

    app.Logger.LogWarning(
        "Frontend integration mode is enabled.");
}

// Swagger
// Disabled during frontend integration mode
if (app.Environment.IsDevelopment() &&
    !frontendIntegrationEnabled)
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

app.UseRouting();

// Enable Frontend CORS
app.UseCors("FrontendPolicy");

// Authentication must come before Authorization
app.UseAuthentication();
app.UseAuthorization();

// Additional authentication requirement
// for frontend integration mode
if (frontendIntegrationEnabled)
{
    app.Use(async (context, next) =>
    {
        var isLogin =
            HttpMethods.IsPost(context.Request.Method) &&
            string.Equals(
                context.Request.Path.Value,
                "/api/auth/login",
                StringComparison.OrdinalIgnoreCase);

        if (!isLogin &&
            context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode =
                StatusCodes.Status401Unauthorized;

            return;
        }

        await next();
    });
}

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
