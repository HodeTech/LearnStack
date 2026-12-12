using System.Net;
using LearnStack.Api.Authentication;
using LearnStack.Api.Identity;
using LearnStack.Tools.Seeder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityAuthorizationHttpProof;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class IdentityAuthorizationHttpTests
{
    [Fact]
    public async Task Removing_only_the_directory_declaration_stops_the_same_signed_admin_before_dispatch()
    {
        await using var proof = await CreateAsync(parent);
        var token = proof.Token(EnglishAdmin, SeedData.English);
        using (var regular = proof.Client())
        using (var allowed = await SendAsync(regular, token))
        {
            Assert.True((await PageAsync(allowed)).GetProperty("items").GetArrayLength() > 0);
            Assert.Equal(1, proof.Observation.DirectoryReads);
        }

        var change = new RemoveDirectoryDeclaration();
        using var modified = proof.Client(services =>
            services.Configure<MvcOptions>(options => options.Conventions.Add(change)));
        using var refused = await SendAsync(modified, token);
        Assert.True(change.Applied);
        await ProblemAsync(refused, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(1, proof.Observation.DirectoryReads);
    }

    // Keep the production route, controller, action and ASP.NET authorization requirement.
    private sealed class RemoveDirectoryDeclaration : IApplicationModelConvention
    {
        public bool Applied { get; private set; }

        public void Apply(ApplicationModel application)
        {
            var controller = Assert.Single(application.Controllers, candidate =>
                candidate.ControllerType.AsType() == typeof(MembershipsController));
            var list = Assert.Single(controller.Actions, action => action.ActionMethod.Name == nameof(MembershipsController.List));
            var metadata = Assert.Single(list.Selectors).EndpointMetadata;
            Assert.Single(metadata.OfType<IAuthorizeData>());
            var declaration = Assert.Single(metadata.OfType<OperationPolicyAttribute>());
            Applied = metadata.Remove(declaration);
        }
    }
}
