using LearnStack.Modules.Education.Application.Seeding;
using LearnStack.Modules.Education.Application.Abstractions;
using LearnStack.Modules.Education.Application.Writing;
using LearnStack.Modules.Education.Domain;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Results;
using LearnStack.SharedKernel.Tenancy;
using LearnStack.SharedKernel.Time;
using MediatR;

using LearnStack.Modules.Customization.Application.Contracts.Definitions;
using LearnStack.Modules.Education.Application.Contracts.Courses;

namespace LearnStack.Modules.Education.Application.Courses;

internal sealed class CreateCourseCommandHandler(ICourseWriteStore courses,
    IExactCustomizationDefinitionReader definitions, ITenantContext tenantContext,
    IUnitOfWork unitOfWork, IAuditSubject auditSubject, IClock clock, ISeedEducationWriteGuard seedGuard)
    : IRequestHandler<CreateCourseCommand, Result<CourseWriteDto>>
{
    public async Task<Result<CourseWriteDto>> Handle(CreateCourseCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (EducationWriteSupport.Context<CourseWriteDto>(tenantContext) is { } unresolved) return unresolved;
        if (EducationWriteSupport.Access(request.ContentAccess) is not { } access)
            return EducationWriteSupport.Field<CourseWriteDto>(nameof(request.ContentAccess), "lockey_education_content_access_invalid");
        if (!await seedGuard.PrepareAsync(request, cancellationToken)) return Result<CourseWriteDto>.Fail(seedGuard.Failure);
        if (request is { LevelTaxonomyKey: { } key, LevelTaxonomySchemaVersion: { } version, LevelBandKey: { } bandKey })
        {
            var taxonomy = await definitions.ReadTaxonomyAsync(key, version,
                DefinitionReadPurpose.NewBinding, cancellationToken);
            if (taxonomy.IsFailure) return Result<CourseWriteDto>.Fail(taxonomy.Error);
            if (!taxonomy.Value.Bands.Any(band => band.Key == bandKey))
                return EducationWriteSupport.Field<CourseWriteDto>("LevelBandKey", "lockey_education_band_invalid");
        }
        if (!seedGuard.IsCurrent(request)) return EducationWriteSupport.Code<CourseWriteDto>("lockey_business_rule_violation");
        var root = Course.Create(CourseId.From(request.CourseId), tenantContext.TenantId, tenantContext.OrganizationId,
            request.SlugKey, access, clock, tenantContext.UserId ?? UserId.SystemActor,
            request.LevelTaxonomyKey, request.LevelTaxonomySchemaVersion, request.LevelBandKey);
        auditSubject.Designate(root);
        return await EducationWriteSupport.SaveAsync(() => courses.AddAsync(root, cancellationToken),
            () => EducationWriteSupport.Dto(root), unitOfWork);
    }
}
