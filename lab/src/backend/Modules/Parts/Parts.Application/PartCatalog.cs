using Parts.Contracts;

namespace Parts.Application;

internal sealed class PartCatalog(IPartRepository repository) : IPartCatalog
{
    public async Task<IReadOnlyList<PartSummary>> ListAsync(CancellationToken cancellationToken) =>
        (await repository.ListAsync(cancellationToken))
            .Select(part => new PartSummary(part.Code, part.Name, part.Category, part.MinimumStock))
            .ToArray();
}