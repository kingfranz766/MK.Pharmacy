using ClosedXML.Excel;
using DocumentFormat.OpenXml.Office2010.PowerPoint;
using iText.Kernel.Pdf;
using iText.StyledXmlParser.Jsoup.Nodes;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MK.Pharmacy.Data;
using MK.Pharmacy.Models;
using MK.Pharmacy.Services;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Document = iTextSharp.text.Document;

namespace MK.Pharmacy.Controllers
{
    public class POSController : Controller
    {
        private readonly ILogger<POSController> _logger;
        private readonly CoreLinkContext _context;
        private readonly AuditService _auditService;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _configuration;

        public POSController(
            ILogger<POSController> logger,
            CoreLinkContext context,
            AuditService auditService,
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration)
        {
            _logger = logger;
            _context = context;
            _auditService = auditService;
            _httpClientFactory = httpClientFactory;
            _configuration = configuration;
        }

        public async Task<IActionResult> Index()
        {
            var storeId = HttpContext.Session.GetInt32("StoreId");
            if (storeId == null)
            {
                TempData["Error"] = "You need to be logged-in to access Corelink.";
                return RedirectToAction("Index", "Login");
            }

            var products = await _context.Products
                .Include(p => p.Category)
                .Include(p => p.Brand)
                .Where(p => !p.IsArchived && p.StoreId == storeId)
                .OrderBy(p => p.Name)
                .ToListAsync();

            // Get customer info from session
            var customerName = HttpContext.Session.GetString("CustomerName") ?? "";
            var customerPhone = HttpContext.Session.GetString("CustomerPhone") ?? "";
            var discountPercentage = HttpContext.Session.GetString("DiscountPercentage") ?? "";

            var viewModel = new POSViewModel
            {
                Products = products,
                Categories = await _context.Categories
                    .Where(c => c.StoreId == storeId)
                    .OrderBy(c => c.Name)
                    .ToListAsync(),
                Brands = await _context.Brands
                    .Where(b => b.StoreId == storeId)
                    .OrderBy(b => b.Name)
                    .ToListAsync(),
                CartItems = GetCart(),
            };

            CalculateTotals(viewModel);

            // Pass customer info to view
            ViewBag.CustomerName = customerName;
            ViewBag.CustomerPhone = customerPhone;
            ViewBag.DiscountPercentage = discountPercentage;

            return View(viewModel);
        }

        [HttpGet]
        public async Task<IActionResult> ExportTransactions(string search = "", DateTime? dateFrom = null, DateTime? dateTo = null)
        {
            var storeId = HttpContext.Session.GetInt32("StoreId");
            var store = _context.Stores.FirstOrDefault(s => s.Id == storeId.Value);
            var storeName = store != null ? store.Name.Replace(" ", "_") : "Store";

            if (storeId == null)
            {
                TempData["Error"] = "You need to be logged-in to access Corelink.";
                return RedirectToAction("Index", "Login");
            }

            var transactions = _context.Transactions
                .Include(t => t.Sales).ThenInclude(s => s.Product)
                .Include(t => t.Cashier)
                .Where(t => t.Sales.Any(s => s.StoreId == storeId.Value))
                .OrderByDescending(t => t.TransactionDate)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
                transactions = transactions.Where(t =>
                    t.TransactionNumber.Contains(search) ||
                    (t.CustomerName != null && t.CustomerName.Contains(search))
                );

            if (dateFrom.HasValue)
                transactions = transactions.Where(t => t.TransactionDate >= dateFrom.Value);
            if (dateTo.HasValue)
                transactions = transactions.Where(t => t.TransactionDate < dateTo.Value.AddDays(1));

            var transactionList = await transactions.ToListAsync();

            // Create PDF document
            using var memoryStream = new MemoryStream();
            var document = new Document(PageSize.A4.Rotate(), 15, 15, 15, 15);
            var writer = iTextSharp.text.pdf.PdfWriter.GetInstance(document, memoryStream);

            document.Open();

            // Add title
            var titleFont = FontFactory.GetFont(FontFactory.HELVETICA_BOLD, 16, BaseColor.DARK_GRAY);
            var headerFont = FontFactory.GetFont(FontFactory.HELVETICA_BOLD, 10, BaseColor.WHITE);
            var normalFont = FontFactory.GetFont(FontFactory.HELVETICA, 9, BaseColor.BLACK);
            var smallFont = FontFactory.GetFont(FontFactory.HELVETICA, 8, BaseColor.DARK_GRAY);

            // Title
            var title = new Paragraph($"Transaction Report - {store?.Name}", titleFont);
            title.Alignment = iTextSharp.text.Element.ALIGN_CENTER;
            title.SpacingAfter = 10f;
            document.Add(title);

            // Filter information
            var filterInfo = new Paragraph();
            filterInfo.Add(new Chunk($"Generated on: {DateTime.Now:yyyy-MM-dd HH:mm:ss}", smallFont));
            filterInfo.Add(Chunk.NEWLINE);

            if (dateFrom.HasValue || dateTo.HasValue || !string.IsNullOrEmpty(search))
            {
                filterInfo.Add(new Chunk("Filters Applied: ", smallFont));
                var filters = new List<string>();
                if (dateFrom.HasValue) filters.Add($"From: {dateFrom.Value:yyyy-MM-dd}");
                if (dateTo.HasValue) filters.Add($"To: {dateTo.Value:yyyy-MM-dd}");
                if (!string.IsNullOrEmpty(search)) filters.Add($"Search: '{search}'");
                filterInfo.Add(new Chunk(string.Join(", ", filters), smallFont));
            }

            filterInfo.SpacingAfter = 15f;
            document.Add(filterInfo);

            // Create table
            var table = new PdfPTable(7);
            table.WidthPercentage = 100;
            table.SetWidths(new float[] { 1.5f, 1.5f, 1.2f, 2f, 1f, 1f, 1f });

            // Add table headers
            var headers = new[] { "Transaction #", "Date & Time", "Customer", "Items", "Total", "Payment", "Cashier" };
            foreach (var header in headers)
            {
                var cell = new PdfPCell(new Phrase(header, headerFont));
                cell.BackgroundColor = new BaseColor(51, 156, 158); // Your theme color
                cell.HorizontalAlignment = iTextSharp.text.Element.ALIGN_CENTER;
                cell.Padding = 5;
                table.AddCell(cell);
            }

            // Add transaction data
            foreach (var t in transactionList)
            {
                // Transaction Number
                table.AddCell(new PdfPCell(new Phrase(t.TransactionNumber ?? "N/A", normalFont)) { Padding = 4 });

                // Date & Time
                table.AddCell(new PdfPCell(new Phrase(t.TransactionDate.ToString("yyyy-MM-dd HH:mm"), normalFont)) { Padding = 4 });

                // Customer
                table.AddCell(new PdfPCell(new Phrase(string.IsNullOrEmpty(t.CustomerName) ? "Walk-in" : t.CustomerName, normalFont)) { Padding = 4 });

                // Items - Show ALL items with bullet points and prices
                var itemsText = string.Join("\n", t.Sales
                    .Where(s => s.Product != null)
                    .Select(s => $"• {s.Product.Name} (x{s.Quantity}) - ₱{s.UnitPrice:F2} each"));

                var itemsCell = new PdfPCell(new Phrase(itemsText, normalFont))
                {
                    Padding = 4,
                    MinimumHeight = Math.Max(20f, t.Sales.Count * 10f)
                };
                table.AddCell(itemsCell);

                // Total
                table.AddCell(new PdfPCell(new Phrase($"₱{t.Total:F2}", normalFont)) { Padding = 4 });

                // Payment Method
                var paymentCell = new PdfPCell(new Phrase(t.PaymentMethod ?? "Cash", normalFont)) { Padding = 4 };
                paymentCell.HorizontalAlignment = iTextSharp.text.Element.ALIGN_CENTER;
                table.AddCell(paymentCell);

                // Cashier
                table.AddCell(new PdfPCell(new Phrase(t.Cashier?.Firstname ?? "Staff", normalFont)) { Padding = 4 });
            }

            document.Add(table);

            // Add summary
            document.Add(new Paragraph("\n"));
            var summary = new Paragraph();
            summary.Add(new Chunk("Summary Statistics:", FontFactory.GetFont(FontFactory.HELVETICA_BOLD, 10, BaseColor.DARK_GRAY)));
            summary.Add(Chunk.NEWLINE);
            summary.Add(new Chunk($"Total Transactions: {transactionList.Count}", normalFont));
            summary.Add(Chunk.NEWLINE);
            summary.Add(new Chunk($"Total Revenue: ₱{transactionList.Sum(t => t.Total):F2}", normalFont));
            summary.Add(Chunk.NEWLINE);

            // Payment method breakdown
            var paymentBreakdown = transactionList
                .GroupBy(t => t.PaymentMethod ?? "Cash")
                .Select(g => new { Method = g.Key, Count = g.Count(), Total = g.Sum(t => t.Total) });

            summary.Add(new Chunk("Payment Method Breakdown:", FontFactory.GetFont(FontFactory.HELVETICA_BOLD, 9, BaseColor.DARK_GRAY)));
            summary.Add(Chunk.NEWLINE);

            foreach (var breakdown in paymentBreakdown)
            {
                summary.Add(new Chunk($"  {breakdown.Method}: {breakdown.Count} transactions (₱{breakdown.Total:F2})", smallFont));
                summary.Add(Chunk.NEWLINE);
            }

            summary.SpacingBefore = 10f;
            document.Add(summary);

            // Add footer
            document.Add(new Paragraph("\n\n"));
            var footer = new Paragraph($"Report generated by MK.Pharmacy POS System • Page 1 of 1", smallFont);
            footer.Alignment = iTextSharp.text.Element.ALIGN_CENTER;
            document.Add(footer);

            document.Close();

            await _auditService.LogAsync(
                action: "Create",
                domain: "Export",
                details: "Exported all transactions record as PDF."
            );

            var fileName = $"{storeName}_Transactions_{DateTime.Now:yyyyMMddHHmmss}.pdf";
            return File(memoryStream.ToArray(), "application/pdf", fileName);
        }

        [HttpGet]
        public IActionResult GetCartJson()
        {
            var cart = GetCart();
            return Json(CartResponse(cart));
        }

        [HttpGet]
        public IActionResult GetTransactionHistory(string search = "", DateTime? dateFrom = null, DateTime? dateTo = null)
        {
            var storeId = HttpContext.Session.GetInt32("StoreId");
            if (storeId == null)
            {
                return Json(new { success = false, message = "Not logged in" });
            }

            var query = _context.Transactions
                .Include(t => t.Sales)
                    .ThenInclude(s => s.Product)
                .Where(t => t.Sales.Any(s => s.StoreId == storeId.Value))
                .OrderByDescending(t => t.TransactionDate)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(t =>
                    t.TransactionNumber.Contains(search) ||
                    (t.CustomerName != null && t.CustomerName.Contains(search)));
            }

            if (dateFrom.HasValue)
                query = query.Where(t => t.TransactionDate >= dateFrom.Value);
            if (dateTo.HasValue)
            {
                var endDate = dateTo.Value.AddDays(1);
                query = query.Where(t => t.TransactionDate < endDate);
            }

            var transactions = query
                .Select(t => new
                {
                    transactionNumber = t.TransactionNumber,
                    transactionDate = t.TransactionDate,
                    customerName = string.IsNullOrEmpty(t.CustomerName) ? "Walk-in" : t.CustomerName,
                    paymentMethod = t.PaymentMethod,
                    subtotal = t.Subtotal,
                    total = t.Total,
                    discount = t.Discount,
                    discountPercentage = t.DiscountPercentage, 
                    cashReceived = t.CashReceived,
                    change = t.Change,
                    cashierName = t.Cashier.Firstname != null ? t.Cashier.Firstname : "Staff",
                    items = t.Sales.Select(s => new
                    {
                        productId = s.ProductId,
                        productName = s.Product.Name,
                        quantity = s.Quantity,
                        unitPrice = s.UnitPrice,
                        subtotal = s.Quantity * s.UnitPrice
                    }).ToList()
                })
                .ToList();

            return Json(transactions);
        }

        [HttpGet]
        public IActionResult GetTransactionDetails(string transactionNumber)
        {
            var storeId = HttpContext.Session.GetInt32("StoreId");
            if (storeId == null)
            {
                return Json(new { success = false, message = "Not logged in" });
            }

            var transaction = _context.Transactions
                .Include(t => t.Sales)
                    .ThenInclude(s => s.Product)
                .Include(t => t.Cashier)
                .Where(t => t.TransactionNumber == transactionNumber)
                .Where(t => t.Sales.Any(s => s.StoreId == storeId.Value))
                .Select(t => new
                {
                    transactionNumber = t.TransactionNumber,
                    transactionDate = t.TransactionDate,
                    customerName = string.IsNullOrEmpty(t.CustomerName) ? "Walk-in" : t.CustomerName,
                    customerPhone = t.CustomerPhone,
                    paymentMethod = t.PaymentMethod,
                    subtotal = t.Subtotal,
                    total = t.Total,
                    discount = t.Discount,
                    cashReceived = t.CashReceived, // ADD THIS LINE
                    change = t.Change, // ADD THIS LINE IF YOU HAVE A CHANGE FIELD
                    cashierName = t.Cashier.Firstname != null ? t.Cashier.Firstname : "Staff",
                    items = t.Sales.Select(s => new
                    {
                        productId = s.ProductId,
                        productName = s.Product.Name,
                        quantity = s.Quantity,
                        unitPrice = s.UnitPrice,
                        subtotal = s.Quantity * s.UnitPrice
                    }).ToList()
                })
                .FirstOrDefault();

            if (transaction == null)
            {
                return Json(new { success = false, message = "Transaction not found" });
            }

            return Json(new { success = true, transaction });
        }

        #region Cart Actions
        [HttpPost]
        public IActionResult AddToCart([FromBody] AddToCartRequest request)
        {
            try
            {
                var cart = GetCart();
                var product = _context.Products.FirstOrDefault(p => p.Id == request.ProductId);
                if (product == null)
                    return Json(new { success = false, message = "Product not found" });

                if (product.QuantityOnHand < request.Quantity)
                    return Json(new { success = false, message = "Insufficient stock" });

                var existing = cart.FirstOrDefault(i => i.ProductId == request.ProductId);
                if (existing != null)
                {
                    existing.Quantity += request.Quantity;
                    existing.QuantityOnHand = product.QuantityOnHand;
                }
                else
                    cart.Add(new CartItem
                    {
                        ProductId = product.Id,
                        ProductName = product.Name,
                        Price = (float)product.SellingPrice,
                        Quantity = request.Quantity,
                        QuantityOnHand = product.QuantityOnHand
                    });

                SaveCart(cart);
                return Json(CartResponse(cart));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding item to cart");
                return Json(new { success = false, message = "Error adding item to cart" });
            }
        }

        [HttpPost]
        public IActionResult UpdateCartItem([FromBody] UpdateCartRequest request)
        {
            try
            {
                var cart = GetCart();
                var item = cart.FirstOrDefault(i => i.ProductId == request.ProductId);

                if (item != null)
                {
                    var product = _context.Products.FirstOrDefault(p => p.Id == request.ProductId);
                    if (product != null)
                    {
                        if (request.Quantity > product.QuantityOnHand)
                            request.Quantity = product.QuantityOnHand;
                    }

                    if (request.Quantity <= 0)
                        cart.Remove(item);
                    else
                        item.Quantity = request.Quantity;

                    SaveCart(cart);
                }

                return Json(CartResponse(cart));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating cart item");
                return Json(new { success = false, message = "Error updating cart item" });
            }
        }

        [HttpPost]
        public IActionResult RemoveFromCart([FromBody] RemoveFromCartRequest request)
        {
            try
            {
                var cart = GetCart();
                var item = cart.FirstOrDefault(i => i.ProductId == request.ProductId);
                if (item != null)
                {
                    cart.Remove(item);
                    SaveCart(cart);
                }

                return Json(CartResponse(cart));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error removing item from cart");
                return Json(new { success = false, message = "Error removing item from cart" });
            }
        }

        #region Customer Info Session Management
        [HttpPost]
        public IActionResult SaveCustomerInfo([FromBody] SaveCustomerInfoRequest request)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(request.CustomerName))
                    HttpContext.Session.SetString("CustomerName", request.CustomerName);
                else
                    HttpContext.Session.Remove("CustomerName");

                if (!string.IsNullOrWhiteSpace(request.CustomerPhone))
                    HttpContext.Session.SetString("CustomerPhone", request.CustomerPhone);
                else
                    HttpContext.Session.Remove("CustomerPhone");

                return Json(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving customer info");
                return Json(new { success = false, message = "Error saving customer info" });
            }
        }

        [HttpPost]
        public IActionResult SaveDiscount([FromBody] SaveDiscountRequest request)
        {
            try
            {
                // Use InvariantCulture to ensure consistent formatting
                HttpContext.Session.SetString("DiscountPercentage",
                    request.DiscountPercentage.ToString(CultureInfo.InvariantCulture));

                return Json(new
                {
                    success = true,
                    savedValue = request.DiscountPercentage
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving discount");
                return Json(new { success = false, message = "Error saving discount" });
            }
        }

        [HttpGet]
        public IActionResult GetCustomerInfo()
        {
            var customerName = HttpContext.Session.GetString("CustomerName") ?? "";
            var customerPhone = HttpContext.Session.GetString("CustomerPhone") ?? "";
            var discountPercentageStr = HttpContext.Session.GetString("DiscountPercentage") ?? "0";

            // Try parsing with InvariantCulture
            if (!float.TryParse(discountPercentageStr,
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out var discountPercentage))
            {
                discountPercentage = 0;
            }

            return Json(new
            {
                success = true,
                customerName,
                customerPhone,
                discountPercentage
            });
        }
        #endregion

        [HttpPost]
        [HttpPost]
        public IActionResult ClearCart()
        {
            HttpContext.Session.Remove("Cart");
            HttpContext.Session.Remove("CustomerName");
            HttpContext.Session.Remove("CustomerPhone");
            HttpContext.Session.Remove("DiscountPercentage");

            return Json(new
            {
                success = true,
                cart = new { items = new List<CartItem>(), subtotal = 0f, total = 0f }
            });
        }

        [HttpPost]
        public IActionResult ClearCustomerInfo()
        {
            HttpContext.Session.Remove("CustomerName");
            HttpContext.Session.Remove("CustomerPhone");
            HttpContext.Session.Remove("DiscountPercentage");

            return Json(new { success = true });
        }

        private object CartResponse(List<CartItem> cart)
        {
            var subtotal = cart.Sum(i => i.Subtotal);
            var total = subtotal; // Total equals subtotal (no tax)

            return new
            {
                success = true,
                cart = new
                {
                    items = cart,
                    subtotal,
                    total
                }
            };
        }
        #endregion

        #region PayMongo Integration
        [HttpPost]
        public async Task<IActionResult> CreatePayMongoPayment([FromBody] PayMongoPaymentRequest request)
        {
            try
            {
                var storeId = HttpContext.Session.GetInt32("StoreId");
                if (storeId == null)
                    return Json(new { success = false, message = "Store not selected" });

                if (request.TotalAmount < 20.00m)
                    return Json(new { success = false, message = "Minimum amount for digital payments is ₱20.00" });

                var amountInCents = (long)(request.TotalAmount * 100);

                var baseUrl = $"{Request.Scheme}://{Request.Host}";
                var successUrl = $"{baseUrl}/POS/PaymentReturn?status=success";
                var failedUrl = $"{baseUrl}/POS/PaymentReturn?status=failed";

                var checkoutRequest = new
                {
                    data = new
                    {
                        attributes = new
                        {
                            send_email_receipt = false,
                            show_description = true,
                            show_line_items = true,
                            cancel_url = failedUrl,
                            success_url = successUrl,
                            description = $"POS Transaction - Store {storeId}",
                            line_items = new[]
                            {
                                new
                                {
                                    currency = "PHP",
                                    amount = amountInCents,
                                    description = "POS Purchase",
                                    name = "POS Purchase",
                                    quantity = 1
                                }
                            },
                            payment_method_types = new[] { "gcash", "grab_pay", "card" }
                        }
                    }
                };

                var client = _httpClientFactory.CreateClient();
                var secretKey = _configuration["PayMongo:SecretKey"];

                client.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                        Convert.ToBase64String(Encoding.ASCII.GetBytes($"{secretKey}:")));

                var jsonContent = JsonSerializer.Serialize(checkoutRequest);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                var response = await client.PostAsync("https://api.paymongo.com/v1/checkout_sessions", content);
                var responseContent = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError("PayMongo API error: {StatusCode} - {Response}", response.StatusCode, responseContent);
                    return Json(new { success = false, message = "Payment initialization failed. Please try again." });
                }

                using var document = JsonDocument.Parse(responseContent);
                var checkoutUrl = document.RootElement
                    .GetProperty("data")
                    .GetProperty("attributes")
                    .GetProperty("checkout_url")
                    .GetString();

                var checkoutSessionId = document.RootElement
                    .GetProperty("data")
                    .GetProperty("id")
                    .GetString();

                if (string.IsNullOrEmpty(checkoutUrl))
                    return Json(new { success = false, message = "Failed to create payment session" });

                return Json(new
                {
                    success = true,
                    paymentUrl = checkoutUrl,
                    checkoutSessionId = checkoutSessionId,
                    amount = request.TotalAmount
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PayMongo Checkout creation failed");
                return Json(new { success = false, message = "Payment initialization failed. Please try again." });
            }
        }

        [HttpGet]
        public IActionResult PaymentReturn(string status)
        {
            if (status == "success")
            {
                TempData["PaymentMessage"] = "Payment successful! Your transaction is being processed.";
                TempData["PaymentStatus"] = "success";
            }
            else
            {
                TempData["PaymentMessage"] = "Payment was cancelled or failed. Please try again.";
                TempData["PaymentStatus"] = "cancelled";
            }

            return RedirectToAction("Index");
        }
        #endregion

        #region Transaction Processing
        [HttpPost]
        public async Task<IActionResult> ProcessTransaction([FromBody] ProcessTransactionRequest request)
        {
            using var dbTransaction = _context.Database.BeginTransaction();
            try
            {
                var cart = GetCart();
                if (!cart.Any())
                    return Json(new { success = false, message = "Cart is empty" });

                var userId = HttpContext.Session.GetInt32("UserId");
                if (userId == null)
                    return Json(new { success = false, message = "User not logged in" });

                var storeId = HttpContext.Session.GetInt32("StoreId");
                if (storeId == null)
                    return Json(new { success = false, message = "Store not selected" });

                var user = _context.Users.FirstOrDefault(u => u.Id == userId.Value);
                var cashierName = user != null ? user.Firstname : "Unknown";

                var subtotal = cart.Sum(i => i.Subtotal);

                // ✅ FIX: Calculate total correctly with discount
                var total = Math.Max(0, subtotal - request.DiscountAmount);

                var cashReceived = (float)request.CashReceived;
                var change = (float)request.Change;

                var transaction = new Transaction
                {
                    TransactionNumber = GenerateTransactionNumber(),
                    CustomerName = request.CustomerName,
                    CustomerPhone = request.CustomerPhone,
                    PaymentMethod = request.PaymentMethod,
                    TransactionDate = DateTime.Now,
                    UserId = userId.Value,
                    Subtotal = subtotal,
                    Discount = request.DiscountAmount,
                    DiscountPercentage = request.DiscountPercentage,
                    Total = total, // ✅ Use the calculated total
                    CashReceived = cashReceived,
                    Change = change
                };

                _context.Transactions.Add(transaction);
                await _context.SaveChangesAsync();

                foreach (var item in cart)
                {
                    // ✅ FIX: Calculate the individual item total after discount
                    var itemSubtotal = item.Subtotal;
                    var itemDiscount = (itemSubtotal / subtotal) * request.DiscountAmount;
                    var itemTotal = itemSubtotal - itemDiscount;

                    var sale = new Sale
                    {
                        TransactionId = transaction.Id,
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        UnitPrice = item.Price,
                        Total = itemTotal, // ✅ Store the discounted total for this sale item
                        StoreId = storeId.Value,
                        Date = DateTime.Now
                    };
                    _context.Sales.Add(sale);

                    var product = _context.Products.FirstOrDefault(p => p.Id == item.ProductId);
                    if (product != null)
                    {
                        product.QuantityOnHand -= item.Quantity;
                        _context.Products.Update(product);
                    }
                }

                await _context.SaveChangesAsync();
                await dbTransaction.CommitAsync();

                await _auditService.LogAsync(
                    action: "Create",
                    domain: "POS",
                    recordId: transaction.Id,
                    details: $"Processed {request.PaymentMethod} transaction #{transaction.TransactionNumber} with {cart.Count} item(s), subtotal {subtotal:C}, discount {request.DiscountAmount:C}, total {transaction.Total:C}, cash received {cashReceived:C}, change {change:C}"
                );

                HttpContext.Session.Remove("Cart");

                return Json(new
                {
                    success = true,
                    transactionNumber = transaction.TransactionNumber,
                    cashierName = cashierName
                });
            }
            catch (Exception ex)
            {
                await dbTransaction.RollbackAsync();
                _logger.LogError(ex, "Error processing transaction");
                return Json(new { success = false, message = "Error processing transaction: " + ex.Message });
            }
        }
        #endregion

        #region Helpers
        private List<CartItem> GetCart()
        {
            var json = HttpContext.Session.GetString("Cart");
            if (string.IsNullOrEmpty(json)) return new List<CartItem>();

            try
            {
                return JsonSerializer.Deserialize<List<CartItem>>(json) ?? new List<CartItem>();
            }
            catch
            {
                return new List<CartItem>();
            }
        }

        private void SaveCart(List<CartItem> cart)
        {
            var json = JsonSerializer.Serialize(cart);
            HttpContext.Session.SetString("Cart", json);
        }

        private void CalculateTotals(POSViewModel vm)
        {
            vm.Subtotal = vm.CartItems.Sum(i => i.Subtotal);
            vm.Total = vm.Subtotal; // Total equals subtotal (no tax)
            vm.Discount = 0f;
        }

        private string GenerateTransactionNumber()
        {
            TimeZoneInfo phTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
            DateTime phTime = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, phTimeZone);
            return $"TXN{phTime:yyyyMMddHHmmss}";
        }
        #endregion
    }   

    #region Request Models
    public class PayMongoPaymentRequest
    {
        public decimal TotalAmount { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string CustomerPhone { get; set; } = string.Empty;
    }

    public class AddToCartRequest
    {
        public int ProductId { get; set; }
        public int Quantity { get; set; }
    }

    public class UpdateCartRequest
    {
        public int ProductId { get; set; }
        public int Quantity { get; set; }
    }

    public class SaveCustomerInfoRequest
    {
        public string CustomerName { get; set; } = string.Empty;
        public string CustomerPhone { get; set; } = string.Empty;
    }

    public class SaveDiscountRequest
    {
        public float DiscountPercentage { get; set; }
    }

    public class RemoveFromCartRequest
    {
        public int ProductId { get; set; }
    }

    public class ProcessTransactionRequest
    {
        public string PaymentMethod { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public string CustomerPhone { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
        public float CashReceived { get; set; }
        public float Change { get; set; }
        public float DiscountPercentage { get; set; }
        public float DiscountAmount { get; set; }
    }
    #endregion
}