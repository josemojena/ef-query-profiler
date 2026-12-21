using Microsoft.AspNetCore.Mvc;

namespace ControllersApi.Home;

public sealed class HomeController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => View();
}
