using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MK.Pharmacy.Data;
using MK.Pharmacy.Models;
using MK.Pharmacy.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using OfficeOpenXml;

namespace MK.Pharmacy.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly CoreLinkContext _context;
        private readonly AuditService _auditService;

        public HomeController(ILogger<HomeController> logger, CoreLinkContext context, AuditService auditService)
        {
            _logger = logger;
            _context = context;
            _auditService = auditService;
        }

        public async Task<IActionResult> Index(string range = "today", DateTime? startDate = null, DateTime? endDate = null)
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            var storeId = HttpContext.Session.GetInt32("StoreId");

            if (userId == null || storeId == null)
            {
                TempData["Error"] = "You need to be logged-in to access Corelink.";
                return RedirectToAction("Index", "Login");
            }

            ViewData["IsLoggedIn"] = true;
            ViewData["UserName"] = HttpContext.Session.GetString("UserName");
            ViewData["UserEmail"] = HttpContext.Session.GetString("UserEmail");

            var vm = await GetDashboardData(range, storeId.Value, startDate, endDate);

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

            ViewBag.Ranges = new Dictionary<string, string>
            {
                { "today", "Today" },
                { "this-week", "This week" },
                { "last-week", "Last week" },
                { "this-month", "This month" },
                { "last-month", "Last month" },
                { "this-quarter", "This quarter" },
                { "this-year", "This year" },
                { "all-time", "All time" },
                { "custom", "Custom Range" }
            };

            ViewBag.Range = range;

            return View(vm);
        }

        private async Task<DashboardViewModel> GetDashboardData(string range, int storeId, DateTime? customStart = null, DateTime? customEnd = null)
        {
            DateTime startDate, endDate;
            var today = DateTime.Today;

            if (range == "custom" && customStart.HasValue && customEnd.HasValue)
            {
                startDate = customStart.Value.Date;
                endDate = customEnd.Value.Date.AddHours(23).AddMinutes(59).AddSeconds(59);
            }
            else
            {
                switch (range)
                {
                    case "today":
                        startDate = today.Date;
                        endDate = today.Date.AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;

                    case "this-week":
                        startDate = today.AddDays(-(int)today.DayOfWeek);
                        endDate = startDate.AddDays(6).AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;

                    case "last-week":
                        startDate = today.AddDays(-(int)today.DayOfWeek - 7);
                        endDate = startDate.AddDays(6).AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;

                    case "this-month":
                        startDate = new DateTime(today.Year, today.Month, 1);
                        endDate = startDate.AddMonths(1).AddDays(-1).AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;

                    case "last-month":
                        startDate = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
                        endDate = startDate.AddMonths(1).AddDays(-1).AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;

                    case "this-quarter":
                        int currentQuarter = (today.Month - 1) / 3 + 1;
                        startDate = new DateTime(today.Year, (currentQuarter - 1) * 3 + 1, 1);
                        endDate = startDate.AddMonths(3).AddDays(-1).AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;

                    case "this-year":
                        startDate = new DateTime(today.Year, 1, 1);
                        endDate = new DateTime(today.Year, 12, 31).AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;

                    case "all-time":
                        startDate = DateTime.MinValue;
                        endDate = DateTime.MaxValue;
                        break;

                    default: // today
                        startDate = today.Date;
                        endDate = today.Date.AddHours(23).AddMinutes(59).AddSeconds(59);
                        break;
                }
            }

            ViewBag.StartDate = startDate;
            ViewBag.EndDate = endDate;
            ViewBag.DateRangeDisplay = GetDateRangeDisplay(range, startDate, endDate, customStart, customEnd);

            var sales = await _context.Sales
                .Include(s => s.Product)
                .Include(s => s.Transaction)
                .ThenInclude(t => t.Cashier)
                .Where(s => s.Date >= startDate && s.Date <= endDate && s.StoreId == storeId)
                .AsNoTracking()
                .ToListAsync();

            var bestProducts = sales
                .GroupBy(s => s.Product?.Name)
                .Select(g => new ProductTopViewModel
                {
                    Name = g.Key ?? "N/A",
                    Units = g.Sum(x => x.Quantity),
                    Total = g.Sum(x => x.Total)
                })
                .OrderByDescending(p => p.Units)
                .Take(5)
                .ToList();

            var topCashiers = sales
                .GroupBy(s => s.Transaction?.Cashier?.Firstname)
                .Select(g => new CashierTopViewModel
                {
                    Name = g.Key ?? "N/A",
                    Total = g.Sum(x => x.Total)
                })
                .OrderByDescending(c => c.Total)
                .Take(5)
                .ToList();

            var paymentMethods = sales
                .GroupBy(s => s.Transaction?.PaymentMethod)
                .Select(g => new PaymentMethodViewModel
                {
                    Method = g.Key ?? "N/A",
                    Total = g.Sum(s => s.Total)
                })
                .ToList();

            // Group sales data differently based on the range
            List<SalesByDateViewModel> salesByDate;

            if (range == "today")
            {
                // For today, group by hour
                salesByDate = sales
                    .GroupBy(s => s.Date.Hour)
                    .Select(g => new SalesByDateViewModel
                    {
                        Date = today.AddHours(g.Key), // Use today's date with the hour
                        DateLabel = $"{g.Key:00}:00", // Format as "08:00", "09:00", etc.
                        Cash = g.Where(x => x.Transaction?.PaymentMethod == "Cash").Sum(x => x.Total),
                        Digital = g.Where(x => x.Transaction?.PaymentMethod == "Digital").Sum(x => x.Total)
                    })
                    .OrderBy(x => x.Date.Hour)
                    .ToList();

                // Ensure all hours from 0-23 are represented (fill empty hours with zeros)
                var allHours = Enumerable.Range(0, 24).Select(hour => new SalesByDateViewModel
                {
                    Date = today.AddHours(hour),
                    DateLabel = $"{hour:00}:00",
                    Cash = 0,
                    Digital = 0
                }).ToList();

                foreach (var hourData in salesByDate)
                {
                    var existingHour = allHours.FirstOrDefault(h => h.Date.Hour == hourData.Date.Hour);
                    if (existingHour != null)
                    {
                        existingHour.Cash = hourData.Cash;
                        existingHour.Digital = hourData.Digital;
                    }
                }

                salesByDate = allHours;
            }
            else
            {
                // For other ranges, group by date as before
                salesByDate = sales
                    .GroupBy(s => s.Date.Date)
                    .Select(g => new SalesByDateViewModel
                    {
                        Date = g.Key,
                        DateLabel = g.Key.ToString("MMM dd"),
                        Cash = g.Where(x => x.Transaction?.PaymentMethod == "Cash").Sum(x => x.Total),
                        Digital = g.Where(x => x.Transaction?.PaymentMethod == "Digital").Sum(x => x.Total)
                    })
                    .OrderBy(x => x.Date)
                    .ToList();
            }

            return new DashboardViewModel
            {
                BestProducts = bestProducts,
                TopCashiers = topCashiers,
                PaymentMethods = paymentMethods,
                SalesByDate = salesByDate,
                TotalSales = sales.Sum(x => x.Total),
                TotalUnits = sales.Sum(x => x.Quantity),
                NewCustomers = sales.Select(s => s.Transaction?.CustomerName).Where(n => n != null).Distinct().Count(),
                Range = range
            };
        }

        private string GetDateRangeDisplay(string range, DateTime startDate, DateTime endDate, DateTime? customStart = null, DateTime? customEnd = null)
        {
            switch (range.ToLower())
            {
                case "today":
                    return $"{startDate:MMM dd, yyyy}";

                case "this-quarter":
                    int quarter = (startDate.Month - 1) / 3 + 1;
                    return $"Q{quarter} {startDate.Year}";

                case "this-year":
                    return startDate.Year.ToString();

                case "all-time":
                    return "All Time";

                case "custom":
                    if (customStart.HasValue && customEnd.HasValue)
                    {
                        return $"{customStart.Value:MMM dd, yyyy} - {customEnd.Value:MMM dd, yyyy}";
                    }
                    return "Custom Range";

                case "this-week":
                case "last-week":
                    return $"{startDate:MMM dd} - {endDate:MMM dd, yyyy}";

                case "last-month":
                case "this-month":
                default:
                    return $"{startDate: MMM dd, yyyy}";
            }
        }

        [HttpGet]
        public async Task<IActionResult> ExportDashboard(string range = "this-week", DateTime? startDate = null, DateTime? endDate = null)
        {
            try
            {
                _logger.LogInformation("Starting export for range: {Range}", range);

                var storeId = HttpContext.Session.GetInt32("StoreId");
                var store = _context.Stores.FirstOrDefault(s => s.Id == storeId.Value);

                if (storeId == null)
                {
                    _logger.LogWarning("Export attempted without storeId in session");
                    return Unauthorized();
                }

                var data = await GetDashboardData(range, storeId.Value, startDate, endDate);
                var storeName = store != null ? store.Name.Replace(" ", "_") : "Store";

                // Generate PDF report using QuestPDF
                var pdfBytes = GenerateDashboardPdfReport(data, store?.Name ?? "Store", range);

                await _auditService.LogAsync(
                    action: "Export",
                    domain: "Dashboard",
                    details: $"Exported dashboard PDF report for range: {range}"
                );

                string fileName = $"{storeName}_Dashboard_Report_{range}_{DateTime.Now:yyyyMMddHHmmss}.pdf";
                return File(pdfBytes, "application/pdf", fileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error exporting dashboard");

                if (HttpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest")
                {
                    return Json(new { error = $"Export failed: {ex.Message}" });
                }

                TempData["Error"] = $"Export failed: {ex.Message}";
                return RedirectToAction("Index", new { range });
            }
        }

        private byte[] GenerateDashboardPdfReport(DashboardViewModel data, string storeDisplayName, string range)
        {
            var document = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(2, Unit.Centimetre);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(10));

                    // Header
                    page.Header().Element(c => ComposeHeader(c, storeDisplayName, range));

                    // Content
                    page.Content().Element(c => ComposeContent(c, data));

                    // Footer
                    page.Footer().AlignCenter().Text(text =>
                    {
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" of ");
                        text.TotalPages();
                        text.Span($" | Generated on {DateTime.Now:yyyy-MM-dd HH:mm}");
                    });
                });
            });

            return document.GeneratePdf();
        }

        private void ComposeHeader(IContainer container, string storeName, string range)
        {
            container.Column(column =>
            {
                column.Item().AlignCenter().Text(text =>
                {
                    text.Span($"{storeName} - Dashboard Report").Bold().FontSize(16);
                    text.EmptyLine();
                    text.Span($"Period: {range}").FontSize(12);
                    text.EmptyLine();
                });

                column.Item().LineHorizontal(1).LineColor(Colors.Black);
            });
        }

        private void ComposeContent(IContainer container, DashboardViewModel data)
        {
            container.PaddingVertical(10).Column(column =>
            {
                // Key Performance Metrics
                column.Item().Element(c => ComposePerformanceMetrics(c, data));

                column.Item().PaddingTop(15).Element(c => ComposeBestProducts(c, data.BestProducts));

                column.Item().PaddingTop(15).Element(c => ComposeTopCashiers(c, data.TopCashiers));

                column.Item().PaddingTop(15).Element(c => ComposePaymentMethods(c, data.PaymentMethods));

                column.Item().PaddingTop(15).Element(c => ComposeSalesTrend(c, data.SalesByDate));
            });
        }

        private void ComposePerformanceMetrics(IContainer container, DashboardViewModel data)
        {
            container.Background(Colors.Grey.Lighten3).Padding(10).Column(column =>
            {
                column.Item().Text("KEY PERFORMANCE METRICS").Bold().FontSize(12);

                column.Item().PaddingTop(5).Grid(grid =>
                {
                    grid.Columns(2);
                    grid.Spacing(5);

                    // Sales Metrics
                    grid.Item().Background(Colors.White).Padding(5).Column(col =>
                    {
                        col.Item().Background(Colors.Blue.Lighten4).Padding(2).Text("SALES METRICS").Bold().FontSize(9);
                        col.Item().PaddingTop(2).Text($"Total Sales: ₱{data.TotalSales:N2}");
                        col.Item().Text($"Total Units: {data.TotalUnits}");
                        col.Item().Text($"Avg. Sale per Unit: ₱{(data.TotalUnits > 0 ? data.TotalSales / data.TotalUnits : 0):N2}");
                    });

                    // Customer Metrics
                    grid.Item().Background(Colors.White).Padding(5).Column(col =>
                    {
                        col.Item().Background(Colors.Green.Lighten4).Padding(2).Text("CUSTOMER METRICS").Bold().FontSize(9);
                        col.Item().PaddingTop(2).Text($"New Customers: {data.NewCustomers}");
                        col.Item().Text($"Transactions: {data.SalesByDate?.Sum(s => s.Cash + s.Digital > 0 ? 1 : 0) ?? 0}");
                        col.Item().Text($"Avg. Sale per Transaction: ₱{(data.SalesByDate?.Count > 0 ? data.TotalSales / data.SalesByDate.Count(s => s.Cash + s.Digital > 0) : 0):N2}");
                    });
                });
            });
        }

        private void ComposeBestProducts(IContainer container, List<ProductTopViewModel> bestProducts)
        {
            container.Background(Colors.Grey.Lighten3).Padding(10).Column(column =>
            {
                column.Item().Text("BEST SELLING PRODUCTS").Bold().FontSize(12);

                if (bestProducts?.Any() == true)
                {
                    column.Item().PaddingTop(5).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(3); // Product Name
                            columns.RelativeColumn(2); // Units Sold
                            columns.RelativeColumn(2); // Total Revenue
                        });

                        table.Header(header =>
                        {
                            header.Cell().Background(Colors.Blue.Darken3).Padding(5).Text("Product").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Blue.Darken3).Padding(5).Text("Units Sold").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Blue.Darken3).Padding(5).Text("Total Revenue").FontColor(Colors.White).Bold();
                        });

                        foreach (var product in bestProducts)
                        {
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(product.Name ?? "N/A");
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(product.Units.ToString());
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"₱{product.Total:N2}");
                        }
                    });
                }
                else
                {
                    column.Item().PaddingTop(5).Text("No product data available for this period").Italic();
                }
            });
        }

        private void ComposeTopCashiers(IContainer container, List<CashierTopViewModel> topCashiers)
        {
            container.Background(Colors.Grey.Lighten3).Padding(10).Column(column =>
            {
                column.Item().Text("TOP CASHIERS").Bold().FontSize(12);

                if (topCashiers?.Any() == true)
                {
                    column.Item().PaddingTop(5).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(3); // Cashier Name
                            columns.RelativeColumn(2); // Total Sales
                        });

                        table.Header(header =>
                        {
                            header.Cell().Background(Colors.Green.Darken3).Padding(5).Text("Cashier").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Green.Darken3).Padding(5).Text("Total Sales").FontColor(Colors.White).Bold();
                        });

                        foreach (var cashier in topCashiers)
                        {
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(cashier.Name);
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"₱{cashier.Total:N2}");
                        }
                    });
                }
                else
                {
                    column.Item().PaddingTop(5).Text("No cashier data available for this period").Italic();
                }
            });
        }

        private void ComposePaymentMethods(IContainer container, List<PaymentMethodViewModel> paymentMethods)
        {
            container.Background(Colors.Grey.Lighten3).Padding(10).Column(column =>
            {
                column.Item().Text("PAYMENT METHODS").Bold().FontSize(12);

                if (paymentMethods?.Any() == true)
                {
                    column.Item().PaddingTop(5).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(3); // Payment Method
                            columns.RelativeColumn(2); // Total Amount
                            columns.RelativeColumn(2); // Percentage
                        });

                        table.Header(header =>
                        {
                            header.Cell().Background(Colors.Orange.Darken3).Padding(5).Text("Payment Method").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Orange.Darken3).Padding(5).Text("Total Amount").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Orange.Darken3).Padding(5).Text("Percentage").FontColor(Colors.White).Bold();
                        });

                        var totalSales = paymentMethods.Sum(pm => pm.Total);

                        foreach (var method in paymentMethods)
                        {
                            var percentage = totalSales > 0 ? (method.Total / totalSales * 100) : 0;

                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(method.Method);
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"₱{method.Total:N2}");
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"{percentage:N1}%");
                        }
                    });
                }
                else
                {
                    column.Item().PaddingTop(5).Text("No payment method data available for this period").Italic();
                }
            });
        }

        private void ComposeSalesTrend(IContainer container, List<SalesByDateViewModel> salesByDate)
        {
            container.Background(Colors.Grey.Lighten3).Padding(10).Column(column =>
            {
                column.Item().Text("SALES TREND").Bold().FontSize(12);

                if (salesByDate?.Any() == true)
                {
                    column.Item().PaddingTop(5).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(3); // Date
                            columns.RelativeColumn(2); // Cash Sales
                            columns.RelativeColumn(2); // Digital Sales
                            columns.RelativeColumn(2); // Total Sales
                        });

                        table.Header(header =>
                        {
                            header.Cell().Background(Colors.Purple.Darken3).Padding(5).Text("Date").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Purple.Darken3).Padding(5).Text("Cash Sales").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Purple.Darken3).Padding(5).Text("Digital Sales").FontColor(Colors.White).Bold();
                            header.Cell().Background(Colors.Purple.Darken3).Padding(5).Text("Total Sales").FontColor(Colors.White).Bold();
                        });

                        var recentSales = salesByDate.TakeLast(20); // Limit to most recent 20 entries for readability

                        foreach (var sales in recentSales)
                        {
                            var totalSales = sales.Cash + sales.Digital;

                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(sales.DateLabel);
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"₱{sales.Cash:N2}");
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"₱{sales.Digital:N2}");
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text($"₱{totalSales:N2}");
                        }

                        if (salesByDate.Count > 20)
                        {
                            table.Cell().ColumnSpan(4).Padding(5).Text($"... and {salesByDate.Count - 20} more entries").Italic();
                        }
                    });
                }
                else
                {
                    column.Item().PaddingTop(5).Text("No sales trend data available for this period").Italic();
                }
            });
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}