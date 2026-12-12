using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneGoalDiscover_Backend_Payments.Services.Plans;
using OneGoalDiscover_Helpers.Auth;
using OneGoalDiscover_Models.DTOs.Auth;
using OneGoalDiscover_Models.DTOs.Payments;

namespace OneGoalDiscover_Backend_Payments.Controllers.Plans;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class PlansController(IPlansService plansService) : ControllerBase
{
    private JwtInformationTokenDTO JwtInfo =>
        JwtToken.jwtInformation(Request.Headers["Authorization"].ToString().Replace("Bearer ", ""));

    // ── Público ──────────────────────────────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> GetPlans()
    {
        var plans = await plansService.GetActivePlansAsync(JwtInfo.cfg, JwtInfo.idCompany);
        return Ok(plans);
    }

    // Sin sesión (registro de prueba): la configuración llega como parámetro, no en el token.
    // Solo devuelve el catálogo de planes, que es público.
    [HttpGet("public")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublicPlans([FromQuery] string cfg)
    {
        // cfg es el nombre de la carpeta de configuración: se rechaza cualquier valor que no sea un nombre simple
        if (string.IsNullOrWhiteSpace(cfg) || cfg.Contains("..") || cfg.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return BadRequest(new { message = "Configuración inválida." });

        var plans = await plansService.GetActivePlansAsync(cfg.Trim(), 0);
        return Ok(plans);
    }

    // ── Admin — Planes ───────────────────────────────────────────────────────────
    [HttpGet("admin")]
    public async Task<IActionResult> GetAllPlansAdmin()
    {
        var plans = await plansService.GetAllPlansAdminAsync(JwtInfo.cfg);
        return Ok(plans);
    }

    [HttpGet("admin/{id:int}")]
    public async Task<IActionResult> GetPlan(int id)
    {
        var plan = await plansService.GetPlanAsync(JwtInfo.cfg, id);
        if (plan == null) return NotFound();
        return Ok(plan);
    }

    [HttpPost]
    public async Task<IActionResult> CreatePlan([FromBody] PlanSaveDTO dto)
    {
        dto.IdPlan = 0;
        var newId = await plansService.SavePlanAsync(JwtInfo.cfg, dto);
        return Ok(newId);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdatePlan(int id, [FromBody] PlanSaveDTO dto)
    {
        dto.IdPlan = id;
        await plansService.SavePlanAsync(JwtInfo.cfg, dto);
        return NoContent();
    }

    // Solo con sesión normal: el token de renovación no puede eliminar planes
    [HttpDelete("{id:int}")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    public async Task<IActionResult> DeletePlan(int id)
    {
        await plansService.DeletePlanAsync(JwtInfo.cfg, id);
        return NoContent();
    }

    // ── Admin — Tarifas ──────────────────────────────────────────────────────────

    [HttpGet("tarifas")]
    public async Task<IActionResult> GetTarifas()
    {
        var tarifas = await plansService.GetTarifasAsync(JwtInfo.cfg);
        return Ok(tarifas);
    }

    [HttpPut("tarifas")]
    public async Task<IActionResult> BulkReplaceTarifas([FromBody] List<TarifaBulkDTO> tarifas)
    {
        await plansService.BulkReplaceTarifasAsync(JwtInfo.cfg, tarifas);
        return NoContent();
    }

    // ── Admin — Promociones ──────────────────────────────────────────────────────

    [HttpPost("{id:int}/promociones")]
    public async Task<IActionResult> CreatePromocion(int id, [FromBody] PromocionSaveDTO dto)
    {
        dto.IdPromo = 0;
        dto.IdPlan  = id;
        var newId = await plansService.SavePromocionAsync(JwtInfo.cfg, dto);
        return Ok(newId);
    }

    [HttpPut("promociones/{idPromo:int}")]
    public async Task<IActionResult> UpdatePromocion(int idPromo, [FromBody] PromocionSaveDTO dto)
    {
        dto.IdPromo = idPromo;
        await plansService.SavePromocionAsync(JwtInfo.cfg, dto);
        return NoContent();
    }

    [HttpDelete("promociones/{idPromo:int}")]
    public async Task<IActionResult> DeletePromocion(int idPromo)
    {
        await plansService.DeletePromocionAsync(JwtInfo.cfg, idPromo);
        return NoContent();
    }
}
