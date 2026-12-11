using MassTransit;
using Microsoft.EntityFrameworkCore;
using Contracts;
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

        // The profile's id is the user's id, so a redelivered event must not try to insert it again (a primary-key violation
        // would send the message to the error queue even though the work is already done).
        if (await _dbContext.UserProfiles.AnyAsync(p => p.Id == message.UserId, context.CancellationToken))
        {
            _logger.LogInformation("User profile for {UserId} already exists; ignoring duplicate event.", message.UserId);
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
        await _dbContext.SaveChangesAsync(context.CancellationToken);

        _logger.LogInformation("Successfully created user profile for {UserId}", message.UserId);
    }
}
