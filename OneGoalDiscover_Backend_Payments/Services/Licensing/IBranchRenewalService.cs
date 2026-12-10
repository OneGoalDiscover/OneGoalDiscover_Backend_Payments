using OneGoalDiscover_Models.DTOs.Licensing;
using OneGoalDiscover_Models.DTOs.Payments;
using OneGoalDiscover_Models.Models.System.Licensing;

namespace OneGoalDiscover_Backend_Payments.Services.Licensing;

/// <summary>La sucursal que se renueva, tal como está en la licencia local. Company y Branch solo existen si se puede renovar.</summary>
public sealed record BranchRenewalContext(
    RenovacionContextoDTO Info, LicenseModel? License = null, ClientLicenseModel? Company = null, BranchLicenseModel? Branch = null);

public interface IBranchRenewalService
{
    // Requiere la conexión del cliente ya configurada (cfg)
    Task<BranchRenewalContext> GetContextAsync(int idCompany, int idBranch);

    // Lanza PaymentValidationException si la cantidad contratada rebasa los topes de la empresa o de la instalación
    void EnsureUsersFit(BranchRenewalContext context, int empAdm, int empTotal);

    ExternalBranchCreateRequestDTO BuildRequest(
        BranchRenewalContext context, Guid installationId, DateTime expiresAtUtc, int empAdm, int empTotal, int graceDays, string rfc);
}
