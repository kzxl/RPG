using Rpg.Application.Channels;

namespace Rpg.Api.Endpoints;

public static class ChannelEndpoints
{
    public static RouteGroupBuilder MapChannelEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/channels")
            .WithTags("Channels")
            .RequireRateLimiting("api");

        group.MapGet("/", (ChannelDirectory channels) => Results.Ok(channels.ListChannels()))
            .Produces<IReadOnlyList<ChannelSummaryDto>>(200);

        group.MapGet("/{channelId}", (string channelId, ChannelDirectory channels) =>
        {
            var summary = channels.GetChannelSummary(channelId);
            if (summary == null)
                return ApiProblemHelper.Problem("Channel not found", $"Unknown channel '{channelId}'.", 404, "err.channel.not_found", [new(channelId)]);

            return Results.Ok(new
            {
                Channel = summary,
                RecentChat = channels.GetRecentChat(summary.Id, areaId: null, limit: 30)
            });
        })
        .ProducesProblem(404);

        return group;
    }
}
