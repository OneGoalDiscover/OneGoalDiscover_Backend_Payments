using OneGoalDiscover_Models.DTOs.Licensing;

namespace OneGoalDiscover_Backend_Payments.Services.Infrastructure;

public interface ILicensingClient
{
    /// <summary>
    /// Renueva el contrato de una sucursal en Backend_Licensing tras un pago confirmado. Reemplaza el contrato completo,
    /// y repetir la misma solicitud no cambia nada.
    /// </summary>
    Task<ExternalBranchCreateResultDTO> SaveBranchAsync(ExternalBranchCreateRequestDTO request, CancellationToken ct = default);
}
