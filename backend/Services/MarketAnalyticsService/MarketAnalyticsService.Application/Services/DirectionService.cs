using MarketAnalyticsService.Domain.Dto;
using MarketAnalyticsService.Domain.Models;
using MarketAnalyticsService.Application.Interfaces;

namespace MarketAnalyticsService.Application.Services;

public class DirectionService(IDirectionClient client, IDirectionRepository repository)
{
    public async Task SyncDirections(CancellationToken cancellationToken)
    {
        var directions = await client.FetchDirections(cancellationToken);
        
        var result = new List<Direction>();

        if (directions?.Categories is null) throw new InvalidDataException("HH returned invalid categories.");
        foreach (var category in directions.Categories)
        {
            if (category?.Roles is null) throw new InvalidDataException("HH returned invalid roles.");
            foreach (var role in category.Roles)
            {
                if (role is null || !long.TryParse(role.Id, out var id) || id <= 0 ||
                    string.IsNullOrWhiteSpace(role.Name) || role.Name.Length > 255)
                    throw new InvalidDataException("HH returned an invalid role.");
                var direction = new Direction
                {
                    Id = id,
                    Name = role.Name
                };
            
                result.Add(direction);
            }
        }
        
        if (result.Count == 0) throw new InvalidDataException("HH returned an empty role dictionary.");
        await repository.AddDirections(result, cancellationToken);
    }
    
    public async Task<Direction?> GetDirection(long directionId, CancellationToken cancellationToken)
    {
        var result = await repository.GetDirection(directionId, cancellationToken);
        
        return result;
    }

    public async Task DeleteDirections(CancellationToken cancellationToken)
    {
        await repository.DeleteDirections(cancellationToken);
    }
}
