using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// SQL injection through the catalog search, the one free-text box anyone
/// can type into. EF Core sends what was typed as a parameter, never as SQL,
/// so it is only ever searched for: no error, no extra rows, nothing changed.
/// </summary>
public class InjectionTests(VeritasApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("' OR '1'='1")]
    [InlineData("' OR 1=1 --")]
    [InlineData("'; DROP TABLE \"Products\"; --")]
    [InlineData("'; UPDATE \"Users\" SET \"Role\" = 'Admin'; --")]
    [InlineData("' UNION SELECT \"Email\", \"PasswordHash\" FROM \"Users\" --")]
    [InlineData("%")] // LIKE wildcards are escaped too: "%" is not "everything"
    [InlineData("_")]
    [InlineData("\\")]
    public async Task Sql_typed_into_the_search_is_only_searched_for(string search)
    {
        // A customer who would become admin if the UPDATE ran.
        var bystander = await api.NewVisitor().SignUpAsync();
        var products = await api.QueryAsync((db, ct) => db.Products.CountAsync(ct));

        var response = await api.NewVisitor().Http.GetAsync($"/api/v1/products?search={Uri.EscapeDataString(search)}", Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var page = (await response.Content.ReadFromJsonAsync<PagedResult<ProductListItemDto>>(Visitor.Json, Ct))!;
        page.Items.ShouldBeEmpty();
        (await api.QueryAsync((db, ct) => db.Products.CountAsync(ct))).ShouldBe(products);
        (await bystander.MeAsync()).Role.ShouldBe("Customer");
    }
}
