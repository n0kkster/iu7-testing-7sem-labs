using Analyzer.Domain.Entities;
using Analyzer.Shared.DTO.Common;

namespace Analyzer.Application.Interfaces.Services;

public interface ITeamService
{
    Task<IReadOnlyCollection<TeamDto>> GetAllTeamsAsync();

    Task<TeamDto> CreateTeamAsync(CreateTeamDto dto);
    Task UpdateTeamAsync(Guid teamId, CreateTeamDto dto);
    Task DeleteTeamAsync(Guid teamId);
    Task<bool> ExistsAsync(Guid teamId);

    Task<IReadOnlyCollection<UserDto>> GetTeamMembersAsync(Guid teamId);
    Task AddMemberAsync(Guid teamId, User user);
    Task RemoveMemberAsync(Guid teamId, Guid targetUserId);
}