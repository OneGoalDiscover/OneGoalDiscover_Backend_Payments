using OneGoalDiscover_Backend_Payments.Exceptions;
using OneGoalDiscover_Models.DTOs.Licensing;
using System.Net.Http.Json;

namespace OneGoalDiscover_Backend_Payments.Services.Infrastructure;

public class LicensingClient(HttpClient httpClient, IConfiguration configuration, ILogger<LicensingClient> logger) : ILicensingClient
{
    public async Task<ExternalBranchCreateResultDTO> SaveBranchAsync(ExternalBranchCreateRequestDTO request, CancellationToken ct = default)
    {
        string internalKey = configuration["InternalKeys:LicensingService"] ?? string.Empty;
        httpClient.DefaultRequestHeaders.Remove("X-Internal-Key");
        if (!string.IsNullOrEmpty(internalKey))
            httpClient.DefaultRequestHeaders.Add("X-Internal-Key", internalKey);

        var response = await httpClient.PostAsJsonAsync("api/external/branches", request, ct);

        if (!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(ct);
            logger.LogError(
                "LicensingClient: renovación de sucursal falló. installationId={Id} empresa={Company} sucursal={Branch} status={Status} body={Body}",
                request.InstallationId, request.IdCMP, request.IdBranch, (int)response.StatusCode, body);
            // El detalle queda guardado en el pago (licencia_error) para diagnosticar y reintentar
            throw new PaymentException($"Licensing respondió {(int)response.StatusCode}: {body}");
        }

        return await response.Content.ReadFromJsonAsync<ExternalBranchCreateResultDTO>(ct)
               ?? throw new PaymentException("Licensing respondió sin datos.");
    }
}
