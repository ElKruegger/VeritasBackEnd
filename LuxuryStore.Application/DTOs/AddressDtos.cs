namespace LuxuryStore.Application.DTOs;

// Validation rules for these DTOs live in Validation/AddressValidators.cs.

public class AddressDto
{
    public Guid Id { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public string Line1 { get; set; } = string.Empty;
    public string? Line2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2 code, e.g. "US".</summary>
    public string Country { get; set; } = string.Empty;

    public string? Phone { get; set; }
    public bool IsDefault { get; set; }
}

/// <summary>Body of POST and PUT /api/v1/addresses: the whole address.</summary>
public class SaveAddressDto
{
    public string RecipientName { get; set; } = string.Empty;
    public string Line1 { get; set; } = string.Empty;
    public string? Line2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2 code of a country Véritas ships to.</summary>
    public string Country { get; set; } = string.Empty;

    public string? Phone { get; set; }

    /// <summary>Make it the default address. The first address always is.</summary>
    public bool IsDefault { get; set; }
}
