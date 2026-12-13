using Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UserService.Domain;
using UserService.Infrastructure;

namespace UserService.Consumers;

public class UserRegisteredConsumer : IConsumer<UserRegisteredIntegrationEvent>
{
    private readonly UserDbContext _dbContext;
    private readonly ILogger<UserRegisteredConsumer> _logger;

    public UserRegisteredConsumer(UserDbContext dbContext, ILogger<UserRegisteredConsumer> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<UserRegisteredIntegrationEvent> context)
    {
        var message = context.Message;
        _logger.LogInformation("Consuming UserRegisteredIntegrationEvent for user {UserId}", message.UserId);

        if (await _dbContext.UserProfiles.AnyAsync(p => p.Id == message.UserId, context.CancellationToken))
        {
            _logger.LogInformation("User profile for {UserId} already exists; skipping duplicate event.", message.UserId);
            return;
        }

        var profile = new UserProfile(
            message.UserId,
            message.Email,
            message.FirstName,
            message.LastName,
            message.OrganizationId
        );

        _dbContext.UserProfiles.Add(profile);
        try
        {
            await _dbContext.SaveChangesAsync(context.CancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _logger.LogInformation("User profile for {UserId} was concurrently created; skipping duplicate event.", message.UserId);
            return;
        }

        _logger.LogInformation("Successfully created user profile for {UserId}", message.UserId);
    }
}
