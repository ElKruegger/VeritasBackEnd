using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Services;
using LuxuryStore.Domain.Entities;
using static LuxuryStore.UnitTests.TestHelpers;

namespace LuxuryStore.UnitTests.Application.Services;

/// <summary>AddressService against a substitute repository (no database).</summary>
public class AddressServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAddressRepository _addresses = Substitute.For<IAddressRepository>();
    private readonly AddressService _sut;

    private static readonly Guid UserId = Guid.NewGuid();

    public AddressServiceTests()
    {
        _unitOfWork.Addresses.Returns(_addresses);
        _sut = new AddressService(_unitOfWork);
        Book();
    }

    private void Book(params Address[] addresses) =>
        _addresses.GetForUserAsync(UserId, Arg.Any<CancellationToken>()).Returns(addresses);

    private static Address Saved(bool isDefault = false, int ageDays = 0) => new()
    {
        UserId = UserId,
        RecipientName = "Erick Krug",
        Line1 = "1 Savile Row",
        City = "London",
        State = "London",
        PostalCode = "W1S 3PR",
        Country = "GB",
        IsDefault = isDefault,
        CreatedAt = DateTime.UtcNow.AddDays(-ageDays)
    };

    private static SaveAddressDto Dto(bool isDefault = false) => new()
    {
        RecipientName = "  Erick Krug ",
        Line1 = "350 Fifth Avenue",
        Line2 = "   ",
        City = "New York",
        State = "NY",
        PostalCode = "10118",
        Country = "US",
        IsDefault = isDefault
    };

    [Fact]
    public async Task The_first_address_becomes_the_default_and_is_trimmed()
    {
        var created = await _sut.CreateAsync(UserId, Dto(isDefault: false), Ct);

        created.IsDefault.ShouldBeTrue();
        created.RecipientName.ShouldBe("Erick Krug");
        created.Line2.ShouldBeNull();
        await _addresses.Received(1).AddAsync(Arg.Is<Address>(a => a.UserId == UserId), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_new_default_takes_the_place_of_the_old_one()
    {
        var old = Saved(isDefault: true);
        Book(old);

        var created = await _sut.CreateAsync(UserId, Dto(isDefault: true), Ct);

        created.IsDefault.ShouldBeTrue();
        old.IsDefault.ShouldBeFalse();
        _addresses.Received(1).Update(old);
    }

    [Fact]
    public async Task An_address_book_is_capped()
    {
        Book(Enumerable.Range(0, CheckoutRules.MaxAddressesPerUser).Select(_ => Saved()).ToArray());

        await Should.ThrowAsync<ConflictException>(() => _sut.CreateAsync(UserId, Dto(), Ct));
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Someone_elses_address_is_not_found()
    {
        Book(Saved(isDefault: true));

        await Should.ThrowAsync<NotFoundException>(() => _sut.UpdateAsync(UserId, Guid.NewGuid(), Dto(), Ct));
        await Should.ThrowAsync<NotFoundException>(() => _sut.DeleteAsync(UserId, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task Unticking_the_default_keeps_it_there_must_always_be_one()
    {
        var only = Saved(isDefault: true);
        Book(only);

        var updated = await _sut.UpdateAsync(UserId, only.Id, Dto(isDefault: false), Ct);

        updated.IsDefault.ShouldBeTrue();
        updated.City.ShouldBe("New York");
    }

    [Fact]
    public async Task Deleting_the_default_hands_it_to_the_oldest_remaining_address()
    {
        var defaultOne = Saved(isDefault: true, ageDays: 1);
        var newer = Saved(ageDays: 2);
        var oldest = Saved(ageDays: 9);
        Book(defaultOne, newer, oldest);

        await _sut.DeleteAsync(UserId, defaultOne.Id, Ct);

        _addresses.Received(1).Remove(defaultOne);
        oldest.IsDefault.ShouldBeTrue();
        newer.IsDefault.ShouldBeFalse();
        _addresses.Received(1).Update(oldest);
    }
}
