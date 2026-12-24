using Microsoft.AspNetCore.Mvc;

namespace ASPDOTNET.Controllers
{
    // STUDENT page: empty for now (it will be built again later).
    public class StudentController : Controller
    {
        [HttpGet]
        public IActionResult Index()
        {
            return View();
        }
    }
}