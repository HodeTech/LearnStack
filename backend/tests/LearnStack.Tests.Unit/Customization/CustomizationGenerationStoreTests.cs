using FluentAssertions;
using LearnStack.Modules.Customization.Infrastructure.Persistence;
using LearnStack.Modules.Customization.Infrastructure.Projections;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LearnStack.Tests.Unit.Customization;

public sealed class CustomizationGenerationStoreTests
{
    [Fact]
    public async Task A_bump_without_an_ambient_transaction_refuses_before_dirtying_the_scope()
    {
        await using var db = new CustomizationDbContext(new DbContextOptionsBuilder<CustomizationDbContext>()
            .UseNpgsql("Host=model-only;Database=model-only;Username=model-only").Options,
            StaticTenantContextAccessor.Unresolved);
        var reads = new CustomizationReadState();
        var store = new CustomizationGenerationStore(db, reads);
        var bump = () => store.BumpAsync(TenantId.From(Guid.CreateVersion7()));
        await bump.Should().ThrowAsync<InvalidOperationException>().WithMessage("*write transaction*");
        reads.IsDirty.Should().BeFalse();
    }
}
