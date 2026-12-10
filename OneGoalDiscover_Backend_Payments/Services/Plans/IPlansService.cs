using OneGoalDiscover_Models.DTOs.Payments;

namespace OneGoalDiscover_Backend_Payments.Services.Plans;

public interface IPlansService
{
    // Público — wizard de suscripción
    Task<List<PlanDTO>> GetActivePlansAsync(string cfg, short idCompany, CancellationToken ct = default);

    // Admin — planes
    Task<List<PlanAdminDTO>> GetAllPlansAdminAsync(string cfg, CancellationToken ct = default);
    Task<PlanAdminDTO?> GetPlanAsync(string cfg, int idPlan, CancellationToken ct = default);
    Task<int> SavePlanAsync(string cfg, PlanSaveDTO dto, CancellationToken ct = default);
    // Elimina el plan y sus promociones; falla si ya tiene pagos
    Task DeletePlanAsync(string cfg, int idPlan, CancellationToken ct = default);

    // Admin — tarifas globales
    Task<List<TarifaBulkDTO>> GetTarifasAsync(string cfg, CancellationToken ct = default);
    Task BulkReplaceTarifasAsync(string cfg, List<TarifaBulkDTO> tarifas, CancellationToken ct = default);

    // Admin — promociones
    Task<int> SavePromocionAsync(string cfg, PromocionSaveDTO dto, CancellationToken ct = default);
    Task DeletePromocionAsync(string cfg, int idPromo, CancellationToken ct = default);
}
