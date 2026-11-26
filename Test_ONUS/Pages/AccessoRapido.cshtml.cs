using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Test_ONUS.Data;

namespace Test_ONUS.Pages
{
    public class AccessoRapidoModel : PageModel
    {
        private readonly ApplicationDbContext _context;
        private readonly IDataProtectionProvider _dataProtectionProvider;

        public AccessoRapidoModel(
            ApplicationDbContext context,
            IDataProtectionProvider dataProtectionProvider)
        {
            _context = context;
            _dataProtectionProvider = dataProtectionProvider;
        }

        public async Task<IActionResult> OnGetAsync(string? t)
        {
            if (string.IsNullOrWhiteSpace(t))
                return RedirectToPage("/Login");

            try
            {
                // 1. Verifica firma e scadenza del Magic Link (valido 30 giorni per l'attivazione)
                var linkProtector = _dataProtectionProvider
                    .CreateProtector("Onus.MagicLink.v1")
                    .ToTimeLimitedDataProtector();

                var payload = linkProtector.Unprotect(t); // Formato: "Atleta:{Id}:{SquadraId}"
                var parts = payload.Split(':');

                if (parts.Length != 3 ||
                    parts[0] != "Atleta" ||
                    !int.TryParse(parts[1], out int atletaId) ||
                    !int.TryParse(parts[2], out int squadraId))
                {
                    return RedirectToPage("/Login");
                }

                // 2. Verifica che l'atleta esista ancora e appartenga alla squadra
                var atleta = await _context.Atleti
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == atletaId && a.SquadraId == squadraId);

                if (atleta == null)
                    return RedirectToPage("/Login");

                // 3. Popola la Sessione
                HttpContext.Session.SetInt32("UserId", atleta.Id);
                HttpContext.Session.SetString("Ruolo", "Atleta");
                HttpContext.Session.SetString("Nome", atleta.Nome);
                HttpContext.Session.SetString("Cognome", atleta.Cognome);
                HttpContext.Session.SetString("NomeCompleto", $"{atleta.Nome} {atleta.Cognome}");
                HttpContext.Session.SetInt32("SquadraId", atleta.SquadraId);
                HttpContext.Session.SetInt32("Altezza", atleta.Altezza);
                HttpContext.Session.SetString("Peso", atleta.Peso.ToString(CultureInfo.InvariantCulture));

                // 4. Imposta Cookie Auth di ASP.NET Core (180 giorni)
                var claims = new List<Claim>
                {
                    new Claim(ClaimTypes.NameIdentifier, atleta.Id.ToString()),
                    new Claim(ClaimTypes.Name, $"{atleta.Nome} {atleta.Cognome}"),
                    new Claim(ClaimTypes.Role, "Atleta")
                };
                var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                await HttpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(identity),
                    new AuthenticationProperties
                    {
                        IsPersistent = true,
                        ExpiresUtc = DateTimeOffset.UtcNow.AddDays(180)
                    });

                // 5. Salva il cookie cifrato OnusAuth per 180 giorni
                var authProtector = _dataProtectionProvider.CreateProtector("Onus.Auth.v1");
                var protectedCookie = authProtector.Protect($"Atleta:{atleta.Id}");

                Response.Cookies.Append("OnusAuth", protectedCookie, new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Lax,
                    IsEssential = true,
                    Expires = DateTimeOffset.UtcNow.AddDays(180)
                });

                // 6. Porta l'atleta direttamente alla Dashboard
                return RedirectToPage("/Dashboard");
            }
            catch
            {
                // Link scaduto o non valido
                TempData["Errore"] = "Il link di accesso rapido è scaduto o non valido. Chiedi un nuovo link al preparatore o accedi con Google.";
                return RedirectToPage("/Login");
            }
        }
    }
}