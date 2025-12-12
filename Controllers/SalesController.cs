using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using MK.Pharmacy.Data;
using MK.Pharmacy.Models;

namespace MK.Pharmacy.Controllers
{
    public class SalesController : Controller
    {
        private readonly CoreLinkContext _context;

        public SalesController(CoreLinkContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index(string range = "today", DateTime? startDate = null, DateTime? endDate = null)
        {
            var storeId = HttpContext.Session.GetInt32("StoreId");
            if (storeId == null)
            {
                TempData["Error"] = "You need to be logged-in to access Corelink.";
                return RedirectToAction("Index", "Login");
            }

            var (dateStart, dateEnd) = GetDateRange(range, startDate, endDate);

            // Set custom date values for form
            if (range == "custom" && startDate.HasValue && endDate.HasValue)
            {
                ViewBag.CustomStartDate = startDate.Value.ToString("yyyy-MM-dd");
                ViewBag.CustomEndDate = endDate.Value.ToString("yyyy-MM-dd");
            }
            else
            {
                ViewBag.CustomStartDate = "";
                ViewBag.CustomEndDate = "";
            }

            var products = await _context.Products
                .Include(p => p.Brand)
                .Where(p => p.StoreId == storeId && !p.IsArchived)
                .OrderBy(p => p.Name)
                .ToListAsync();

            var sales = await _context.Sales
                .Include(s => s.Product)
                .ThenInclude(p => p.Brand)
                .Where(s => s.StoreId == storeId)
                .Where(s => range != "all" ? s.Date >= dateStart && s.Date <= dateEnd : true)
                .OrderByDescending(s => s.Date)
                .ToListAsync();

            var totalRevenue = sales.Sum(s => s.Total);
            var salesByBrand = sales
                .Where(s => s.Product?.Brand != null)
                .GroupBy(s => s.Product.Brand.Name)
                .Select(g => new SalesByBrandDto
                {
                    BrandName = g.Key,
                    TotalRevenue = g.Sum(s => s.Total),
                    Percentage = totalRevenue > 0
                        ? (float)(g.Sum(s => s.Total) / totalRevenue * 100) // ✅ Use s.Total instead of calculation
                        : 0
                })
                .ToList();

            var salesOrders = sales.Count;
            var productsPriced = sales.Select(s => s.Product?.Sku).Where(s => s != null).Distinct().Count();
            var salesRevenue = totalRevenue;

            var viewModel = new SalesViewModel
            {
                Products = products,
                Sales = sales,
                SalesByBrand = salesByBrand,
                SelectedRange = range,
                SalesOrders = salesOrders,
                ProductsPriced = productsPriced,
                SalesRevenue = salesRevenue
            };

            ViewBag.RangeOptions = new SelectList(
                new[]
                {
                    new { Value = "today", Text = "Today" },
                    new { Value = "week", Text = "This Week" },
                    new { Value = "last-week", Text = "Last Week" },
                    new { Value = "month", Text = "This Month" },
                    new { Value = "last-month", Text = "Last Month" },
                    new { Value = "quarter", Text = "This Quarter" },
                    new { Value = "year", Text = "This Year" },
                    new { Value = "all", Text = "All Time" },
                    new { Value = "custom", Text = "Custom Range" }
                }, "Value", "Text", viewModel.SelectedRange);

            ViewBag.Range = range;
            ViewBag.StartDate = dateStart;
            ViewBag.EndDate = dateEnd;
            ViewBag.DateRangeDisplay = GetDateRangeDisplay(range, dateStart, dateEnd, startDate, endDate);

            return View(viewModel);
        }

        private (DateTime start, DateTime end) GetDateRange(string range, DateTime? customStart = null, DateTime? customEnd = null)
        {
            var now = DateTime.Now;

            // Handle custom range
            if (range.ToLower() == "custom" && customStart.HasValue && customEnd.HasValue)
            {
                return (customStart.Value.Date, customEnd.Value.Date.AddHours(23).AddMinutes(59).AddSeconds(59));
            }

            switch (range.ToLower())
            {
                case "today":
                    var todayStart = now.Date;
                    var todayEnd = now.Date.AddHours(23).AddMinutes(59).AddSeconds(59);
                    return (todayStart, todayEnd);

                case "week":
                    var startOfWeek = now.Date.AddDays(-(int)now.DayOfWeek + (int)DayOfWeek.Sunday);
                    var endOfWeek = startOfWeek.AddDays(6);
                    return (startOfWeek, endOfWeek);

                case "last-week":
                    var startOfLastWeek = now.Date.AddDays(-(int)now.DayOfWeek + (int)DayOfWeek.Sunday - 7);
                    var endOfLastWeek = startOfLastWeek.AddDays(6);
                    return (startOfLastWeek, endOfLastWeek);

                case "month":
                    var startOfMonth = new DateTime(now.Year, now.Month, 1);
                    var endOfMonth = startOfMonth.AddMonths(1).AddDays(-1);
                    return (startOfMonth, endOfMonth);

                case "last-month":
                    var startOfLastMonth = new DateTime(now.Year, now.Month, 1).AddMonths(-1);
                    var endOfLastMonth = startOfLastMonth.AddMonths(1).AddDays(-1);
                    return (startOfLastMonth, endOfLastMonth);

                case "quarter":
                    int quarterNumber = (now.Month - 1) / 3 + 1;
                    var startOfQuarter = new DateTime(now.Year, (quarterNumber - 1) * 3 + 1, 1);
                    var endOfQuarter = startOfQuarter.AddMonths(3).AddDays(-1);
                    return (startOfQuarter, endOfQuarter);

                case "year":
                    var startOfYear = new DateTime(now.Year, 1, 1);
                    var endOfYear = new DateTime(now.Year, 12, 31);
                    return (startOfYear, endOfYear);

                case "all":
                default:
                    return (DateTime.MinValue, DateTime.MaxValue);
            }
        }

        private string GetDateRangeDisplay(string range, DateTime startDate, DateTime endDate, DateTime? customStart = null, DateTime? customEnd = null)
        {
            switch (range.ToLower())
            {
                case "today":
                    return $"{startDate:MMM dd, yyyy}";
                case "week":
                    return $"{startDate:MMM dd} - {endDate:MMM dd, yyyy}";
                case "last-week":
                    return $"{startDate:MMM dd} - {endDate:MMM dd, yyyy}";
                case "month":
                    return startDate.ToString("MMMM yyyy");
                case "last-month":
                    return startDate.ToString("MMMM yyyy");
                case "quarter":
                    int quarter = (startDate.Month - 1) / 3 + 1;
                    return $"Q{quarter} {startDate.Year}";
                case "year":
                    return startDate.Year.ToString();
                case "all":
                    return "All Time";
                case "custom":
                    if (customStart.HasValue && customEnd.HasValue)
                    {
                        return $"{customStart.Value:MMM dd, yyyy} - {customEnd.Value:MMM dd, yyyy}";
                    }
                    return "Custom Range";
                default:
                    return $"{startDate:MMM dd, yyyy} - {endDate:MMM dd, yyyy}";
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdatePrice(InventoryViewModel model)
        {
            var product = _context.Products.Find(model.EditedProduct.Id);
            if (product != null)
            {
                product.SellingPrice = model.EditedProduct.SellingPrice;
                _context.SaveChanges();
                TempData["SuccessMessage"] = "Price updated successfully!";
            }
            return RedirectToAction("Index");
        }
    }
}