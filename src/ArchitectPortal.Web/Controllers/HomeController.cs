using Microsoft.AspNetCore.Mvc;

namespace ArchitectPortal.Web.Controllers;

public class HomeController : Controller
{
    [HttpGet("/")]
    public IActionResult Index()
    {
        return Redirect("/portal");
    }

    [Route("/error/{code:int}")]
    [IgnoreAntiforgeryToken]
    public IActionResult Error(int code)
    {
        return View("Error", code);
    }
}
