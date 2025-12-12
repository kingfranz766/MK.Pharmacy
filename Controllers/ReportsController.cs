using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using MK.Pharmacy.Data;
using MK.Pharmacy.Models;

namespace MK.Pharmacy.Controllers
{
    public class ReportsController : Controller
    {
        private readonly CoreLinkContext _context;

        public ReportsController(CoreLinkContext context)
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

            DateTime rangeStartDate, rangeEndDate;

            // Handle custom date range
            if (range.ToLower() == "custom" && startDate.HasValue && endDate.HasValue)
            {
                rangeStartDate = startDate.Value.Date;
                rangeEndDate = endDate.Value.Date.AddHours(23).AddMinutes(59).AddSeconds(59);

                ViewBag.CustomStartDate = startDate.Value.ToString("yyyy-MM-dd");
                ViewBag.CustomEndDate = endDate.Value.ToString("yyyy-MM-dd");
            }
            else
            {
                (rangeStartDate, rangeEndDate) = GetDateRange(range);
                ViewBag.CustomStartDate = "";
                ViewBag.CustomEndDate = "";
            }

            var products = await _context.Products
                .Where(p => p.StoreId == storeId && !p.IsArchived)
                .ToListAsync();

            var salesQuery = _context.Sales
                .Where(s => s.StoreId == storeId)
                .Include(s => s.Product)
                .ThenInclude(p => p.Category)
                .AsQueryable();

            if (range.ToLower() != "all")
            {
                salesQuery = salesQuery.Where(s => s.Date >= rangeStartDate && s.Date <= rangeEndDate);
            }

            var sales = await salesQuery.ToListAsync();

            var salesWithProducts = sales
                .Join(products,
                      s => s.ProductId,
                      p => p.Id,
                      (s, p) => new { s.Quantity, s.UnitPrice, s.Total, p.CostPrice })
                .ToList();

            var totalSales = sales.Sum(x => x.Total);
            var unitsSold = sales.Sum(x => x.Quantity);

            var transactionIds = sales.Select(s => s.TransactionId).Distinct().ToList();
            var avgOrderValue = transactionIds.Any()
                ? totalSales / transactionIds.Count
                : 0;

            var totalCost = salesWithProducts.Sum(x => x.Quantity * x.CostPrice);
            var grossMargin = totalSales > 0 ? (totalSales - totalCost) / totalSales * 100 : 0;

            List<string> salesTrendLabels;
            List<float> salesTrendData;
            var now = DateTime.Now;

            // Adjust trend calculation for custom range
            if (range.ToLower() == "custom" && startDate.HasValue && endDate.HasValue)
            {
                var daysDiff = (endDate.Value - startDate.Value).Days + 1;

                if (daysDiff <= 31)
                {
                    // Show daily trend
                    salesTrendLabels = Enumerable.Range(0, daysDiff)
                        .Select(d => startDate.Value.AddDays(d).ToString("MMM dd"))
                        .ToList();
                    salesTrendData = Enumerable.Range(0, daysDiff)
                        .Select(d => sales
                            .Where(s => s.Date.Date == startDate.Value.AddDays(d).Date)
                            .Sum(s => s.Total))
                        .ToList();
                }
                else if (daysDiff <= 365)
                {
                    // Show monthly trend
                    var months = new List<DateTime>();
                    var current = new DateTime(startDate.Value.Year, startDate.Value.Month, 1);
                    var end = new DateTime(endDate.Value.Year, endDate.Value.Month, 1);

                    while (current <= end)
                    {
                        months.Add(current);
                        current = current.AddMonths(1);
                    }

                    salesTrendLabels = months.Select(m => m.ToString("MMM yyyy")).ToList();
                    salesTrendData = months
                        .Select(m => sales
                            .Where(s => s.Date.Year == m.Year && s.Date.Month == m.Month)
                            .Sum(s => s.Total))
                        .ToList();
                }
                else
                {
                    // Show yearly trend
                    var years = sales.Select(s => s.Date.Year).Distinct().OrderBy(y => y).ToList();
                    salesTrendLabels = years.Select(y => y.ToString()).ToList();
                    salesTrendData = years
                        .Select(y => sales
                            .Where(s => s.Date.Year == y)
                            .Sum(s => s.Total))
                        .ToList();
                }
            }
            else
            {
                switch (range.ToLower())
                {
                    case "today":
                        // For today, show hourly trend
                        salesTrendLabels = Enumerable.Range(0, 24)
                            .Select(h => $"{h:00}:00")
                            .ToList();
                        salesTrendData = Enumerable.Range(0, 24)
                            .Select(h => sales
                                .Where(s => s.Date.Hour == h && s.Date.Date == now.Date)
                                .Sum(s => s.Total))
                            .ToList();
                        break;

                    case "week":
                    case "last-week":
                        // For weekly ranges, show daily trend
                        var daysInWeek = 7;
                        salesTrendLabels = Enumerable.Range(0, daysInWeek)
                            .Select(d => rangeStartDate.AddDays(d).ToString("ddd"))
                            .ToList();
                        salesTrendData = Enumerable.Range(0, daysInWeek)
                            .Select(d => sales
                                .Where(s => s.Date.Date == rangeStartDate.AddDays(d).Date)
                                .Sum(s => s.Total))
                            .ToList();
                        break;

                    case "month":
                    case "last-month":
                        int daysInMonth = DateTime.DaysInMonth(rangeStartDate.Year, rangeStartDate.Month);
                        salesTrendLabels = Enumerable.Range(1, daysInMonth).Select(d => d.ToString()).ToList();
                        salesTrendData = Enumerable.Range(1, daysInMonth)
                            .Select(d => sales
                                .Where(s => s.Date.Day == d && s.Date.Month == rangeStartDate.Month && s.Date.Year == rangeStartDate.Year)
                                .Sum(s => s.Total))
                            .ToList();
                        break;

                    case "quarter":
                        int currentQuarter = (rangeStartDate.Month - 1) / 3 + 1;
                        var quarterMonths = Enumerable.Range((currentQuarter - 1) * 3 + 1, 3).ToList();
                        salesTrendLabels = quarterMonths.Select(m => new DateTime(rangeStartDate.Year, m, 1).ToString("MMM")).ToList();
                        salesTrendData = quarterMonths
                            .Select(m => sales
                                .Where(s => s.Date.Month == m && s.Date.Year == rangeStartDate.Year)
                                .Sum(s => s.Total))
                            .ToList();
                        break;

                    case "year":
                        salesTrendLabels = Enumerable.Range(1, 12)
                            .Select(m => new DateTime(rangeStartDate.Year, m, 1).ToString("MMM"))
                            .ToList();
                        salesTrendData = Enumerable.Range(1, 12)
                            .Select(m => sales
                                .Where(s => s.Date.Month == m && s.Date.Year == rangeStartDate.Year)
                                .Sum(s => s.Total))
                            .ToList();
                        break;

                    case "all":
                    default:
                        var years = sales.Select(s => s.Date.Year).Distinct().OrderBy(y => y).ToList();
                        salesTrendLabels = years.Select(y => y.ToString()).ToList();
                        salesTrendData = years
                            .Select(y => sales
                                .Where(s => s.Date.Year == y)
                                .Sum(s => s.Total))
                            .ToList();
                        break;
                }
            }

            var topProducts = sales
                .GroupBy(s => s.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    UnitsSold = g.Sum(x => x.Quantity),
                    TotalSales = g.Sum(x => x.Total)
                })
                .OrderByDescending(x => x.TotalSales)
                .Take(5)
                .ToList();

            var topSellingProducts = topProducts
                .Join(products, t => t.ProductId, p => p.Id, (t, p) => new TopSellingProductDto
                {
                    ProductName = p.Name,
                    UnitsSold = t.UnitsSold,
                    TotalSales = t.TotalSales,
                }).ToList();

            var lowStockProducts = products
                .Where(p => p.QuantityOnHand <= 10)
                .Select(p => new LowStockProductDto
                {
                    Sku = p.Sku,
                    ProductName = p.Name,
                    Quantity = p.QuantityOnHand
                })
                .OrderBy(p => p.Quantity)
                .ToList();

            var categoryMix = sales
                .Where(s => s.Product != null && s.Product.Category != null)
                .GroupBy(s => s.Product.Category.Name)
                .Select(g => new CategoryMixDto
                {
                    CategoryName = g.Key,
                    UnitsSold = g.Sum(x => x.Quantity)
                })
                .OrderByDescending(c => c.UnitsSold)
                .ToList();

            var viewModel = new ReportsViewModel
            {
                Products = products,
                Sales = sales,
                TopSellingProducts = topSellingProducts,
                LowStockProducts = lowStockProducts,
                CategoryMix = categoryMix,
                TotalSales = totalSales,
                UnitsSold = unitsSold,
                AvgOrderValue = avgOrderValue,
                GrossMargin = grossMargin,
                SalesTrendLabels = salesTrendLabels,
                SalesTrendData = salesTrendData
            };

            ViewBag.Range = range;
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
                }, "Value", "Text", range);

            ViewBag.StartDate = rangeStartDate;
            ViewBag.EndDate = rangeEndDate;
            ViewBag.DateRangeDisplay = GetDateRangeDisplay(range, rangeStartDate, rangeEndDate, startDate, endDate);

            return View(viewModel);
        }

        private (DateTime start, DateTime end) GetDateRange(string range)
        {
            var now = DateTime.Now;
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
                    int quarter = (now.Month - 1) / 3 + 1;
                    var startOfQuarter = new DateTime(now.Year, (quarter - 1) * 3 + 1, 1);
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
                    return $"{startDate:MMM dd} - {endDate:MMM dd, yyyy}";
            }
        }
    }
}