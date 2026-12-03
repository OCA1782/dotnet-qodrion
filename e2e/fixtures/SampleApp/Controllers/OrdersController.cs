using Microsoft.AspNetCore.Mvc;
using System.Data.SqlClient;

namespace SampleApp.Controllers;

[ApiController]
[Route("api/orders")]
public class OrdersController : ControllerBase
{
    [HttpGet("{id}")]
    public IActionResult Get(string id)
    {
        try
        {
            using var cmd = new SqlCommand("SELECT * FROM Orders WHERE Id = '" + id + "'");
            return Ok();
        }
        catch { }
        return NotFound();
    }
}
