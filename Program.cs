using System.Text.Json.Serialization;
using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using ExamRosterSystem.Api.Middleware;
using ExamRosterSystem.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

var provider = builder.Configuration["Database:Provider"] ?? "Sqlite";
builder.Services.AddDbContext<AppDbContext>(opt =>
{
    if (provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        opt.UseSqlServer(builder.Configuration.GetConnectionString("SqlServer"));
    else
    {
        var dataDir = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        opt.UseSqlite(builder.Configuration.GetConnectionString("Sqlite") ?? $"Data Source={Path.Combine(dataDir, "examroster.db")}");
    }
});

builder.Services.AddScoped(typeof(CrudService<>));
builder.Services.AddScoped<EnrollmentService>();
builder.Services.AddScoped<ExamService>();
builder.Services.AddScoped<RosterService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<SeedService>();
builder.Services.AddScoped<SelfTestService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<PortalService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<SearchService>();
builder.Services.AddScoped<ConflictService>();
builder.Services.AddScoped<SimulationService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = false, ValidateAudience = false, ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1),
        ValidateIssuerSigningKey = true, IssuerSigningKey = AuthService.SigningKey(builder.Configuration),
        RoleClaimType = System.Security.Claims.ClaimTypes.Role, NameClaimType = System.Security.Claims.ClaimTypes.Name
    };
    o.MapInboundClaims = false;
    o.TokenValidationParameters.RoleClaimType = System.Security.Claims.ClaimTypes.Role;
});
builder.Services.AddAuthorization();

builder.Services.AddControllers(o => o.Filters.Add<ExamRosterSystem.Api.Middleware.AuditFilter>()).AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
});
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(o =>
{
    o.InvalidModelStateResponseFactory = ctx =>
    {
        var errors = ctx.ModelState.Where(e => e.Value!.Errors.Count > 0)
            .ToDictionary(e => e.Key, e => e.Value!.Errors.Select(x => string.IsNullOrEmpty(x.ErrorMessage) ? "Invalid value." : x.ErrorMessage).ToArray());
        return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new
        {
            status = 400, code = "VALIDATION_ERROR", message = "One or more validation errors occurred.", details = errors
        });
    };
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Academic Examination & Roster Management System API",
        Version = "v1",
        Description = "Exam scheduling, room allocation, invigilator duty assignment and utilization reporting. Sign in via POST /api/auth/login, then use Authorize."
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization", Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
        Description = "Paste the token returned by /api/auth/login"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        { new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }, Array.Empty<string>() }
    });
});

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseSwagger();
app.UseSwaggerUI(c => { c.SwaggerEndpoint("/swagger/v1/swagger.json", "Exam Roster API v1"); c.DocumentTitle = "Exam Roster API - Swagger"; });
app.MapControllers();
app.Map("/api/{**rest}", () => Results.NotFound(new { status = 404, code = "NOT_FOUND", message = "Unknown API route." }));

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    if (builder.Configuration.GetValue("Seed:DemoOnFirstRun", true) && !await db.Students.AnyAsync() && !await db.Rooms.AnyAsync())
    {
        var log = await scope.ServiceProvider.GetRequiredService<SeedService>().SeedDemoAsync(false);
        log.ForEach(l => app.Logger.LogInformation("{Line}", l));
    }
}

app.Logger.LogInformation("Database provider: {Provider}", provider);
app.Run();

public partial class Program { }
