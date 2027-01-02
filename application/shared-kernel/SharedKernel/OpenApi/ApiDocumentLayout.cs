namespace SharedKernel.OpenApi;

public enum ApiDocumentLayout
{
    /// <summary>One unfiltered OpenAPI document. Endpoints with no WithGroupName are included.</summary>
    Single,

    /// <summary>
    ///     Two filtered documents: 'account' and 'back-office'. Each endpoint group must declare WithGroupName.
    /// </summary>
    AccountAndBackOffice
}
