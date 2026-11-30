using Analyzer.Domain.Entities;
using Analyzer.Shared.DTO.Common;

namespace Analyzer.Application.Interfaces.Services;

public interface IAvatarService
{
    Task<Guid> UploadNewAvatarAsync(Guid userId, Stream fileStream);
    Task<IReadOnlyCollection<AvatarDto>> GetAvatarHistoryAsync(Guid userId);
    Task<Avatar?> GetAvatarFileAsync(Guid avatarId);
    Task DeleteAvatarAsync(Guid userId, Guid avatarId);
}

