using System.Linq.Expressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using MK.Pharmacy.Data;
using MK.Pharmacy.Models;
using MK.Pharmacy.Services;

namespace MK.Pharmacy.Controllers
{
    public class InventoryController : Controller
    {
        private readonly CoreLinkContext _context;
        private readonly AuditService _auditService;
        public InventoryController(CoreLinkContext context, AuditService auditService)
        {
            _context = context;
            _auditService = auditService;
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
            .Where(p => p.StoreId == storeId)
            .Include(p => p.Category)
            .Include(p => p.Brand)
            .Include(p => p.Batches)
            .OrderBy(p => p.IsArchived)
            .ThenBy(p => p.Name)
            .ToListAsync();


            var model = new InventoryViewModel
            {
                Products = products,
                Categories = _context.Categories
                    .Where(c => c.StoreId == storeId)
                    .OrderBy(c => c.Name)
                    .ToList(),
                Brands = _context.Brands
                    .Where(b => b.StoreId == storeId)
                    .OrderBy(b => b.Name)
                    .ToList()
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddProduct(InventoryViewModel model)
        {
            try
            {
                var storeId = HttpContext.Session.GetInt32("StoreId");
                if (storeId == null) return RedirectToAction("Index", "Login");

                // Trim SKU
                var newSku = model.NewProduct.Sku?.Trim();
                if (string.IsNullOrWhiteSpace(newSku))
                {
                    TempData["ErrorMessage"] = "SKU is required.";
                    return RedirectToAction("Index");
                }

                // Check if SKU already exists
                var skuExists = await _context.Products
                    .AnyAsync(p => p.StoreId == storeId.Value && p.Sku.ToLower() == newSku.ToLower());

                if (skuExists)
                {
                    TempData["ErrorMessage"] = $"A product with SKU \"{newSku}\" already exists in this store.";
                    return RedirectToAction("Index");
                }

                // Handle new Category
                if (!string.IsNullOrWhiteSpace(model.NewCategory?.Name))
                {
                    var categoryName = model.NewCategory.Name.Trim();
                    var category = await _context.Categories
                        .FirstOrDefaultAsync(c => c.StoreId == storeId && c.Name.ToLower() == categoryName.ToLower());

                    if (category == null)
                    {
                        category = new Category { Name = categoryName, StoreId = storeId.Value };
                        _context.Categories.Add(category);
                        await _context.SaveChangesAsync();

                        await _auditService.LogAsync(
                            action: "Create",
                            domain: "Inventory",
                            recordId: category.Id,
                            details: $"Created new category: {categoryName}"
                        );
                    }

                    model.NewProduct.CategoryId = category.Id;
                }

                // Handle new Brand
                if (!string.IsNullOrWhiteSpace(model.NewBrand?.Name))
                {
                    var brandName = model.NewBrand.Name.Trim();
                    var brand = await _context.Brands
                        .FirstOrDefaultAsync(b => b.StoreId == storeId && b.Name.ToLower() == brandName.ToLower());

                    if (brand == null)
                    {
                        brand = new Brand { Name = brandName, StoreId = storeId.Value };
                        _context.Brands.Add(brand);
                        await _context.SaveChangesAsync();

                        await _auditService.LogAsync(
                            action: "Create",
                            domain: "Inventory",
                            recordId: brand.Id,
                            details: $"Created new brand: {brandName})"
                        );
                    }

                    model.NewProduct.BrandId = brand.Id;
                }

                // Add product
                model.NewProduct.StoreId = storeId.Value;
                model.NewProduct.Sku = newSku;
                _context.Products.Add(model.NewProduct);
                await _context.SaveChangesAsync();

                // Now add initial batch (optional if Quantity > 0)
                if (model.NewProduct.QuantityOnHand > 0)
                {
                    var batch = new ProductBatch
                    {
                        ProductId = model.NewProduct.Id,
                        BatchNumber = GenerateBatchNumber(model.NewProduct.Id),
                        Quantity = model.NewProduct.QuantityOnHand,
                        ExpirationDate = model.NewStock.ExpirationDate,
                        CreatedAt = DateTime.UtcNow
                    };

                    _context.ProductBatches.Add(batch);
                    await _context.SaveChangesAsync();

                    await _auditService.LogAsync(
                        action: "Create",
                        domain: "Inventory",
                        recordId: batch.Id,
                        details: $"Created batch {batch.BatchNumber} for product {model.NewProduct.Name} with {batch.Quantity} qty."
                    );
                }

                await _auditService.LogAsync(
                    action: "Create",
                    domain: "Inventory",
                    recordId: model.NewProduct.Id,
                    details: $"Created new product: {model.NewProduct.Name} (SKU: {model.NewProduct.Sku})"
                );

                TempData["SuccessMessage"] = "Product added successfully.";
                return RedirectToAction("Index");
            }
            catch
            {
                TempData["ErrorMessage"] = "Something went wrong, try again later.";
                return RedirectToAction("Index");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditProduct([Bind("Id,Name,Sku,CostPrice,SellingPrice,CategoryId,BrandId,StoreId")] Product editedProduct)
        {
            try
            {
                if (!ModelState.IsValid)
                {
                    TempData["ErrorMessage"] = "There was an error in the updating process, try again later.";
                    return RedirectToAction("Index");
                }

                // Fetch the product from DB first
                var productInDb = await _context.Products.FindAsync(editedProduct.Id);
                if (productInDb == null)
                {
                    TempData["ErrorMessage"] = "There was an error in the updating process, try again later.";
                    return NotFound();
                }

                // Update only the editable fields
                productInDb.Name = editedProduct.Name;
                productInDb.Sku = editedProduct.Sku;
                productInDb.CostPrice = editedProduct.CostPrice;
                productInDb.SellingPrice = editedProduct.SellingPrice;
                productInDb.CategoryId = editedProduct.CategoryId;
                productInDb.BrandId = editedProduct.BrandId;
                productInDb.StoreId = editedProduct.StoreId;

                // StoreId is preserved automatically

                await _context.SaveChangesAsync();

                await _auditService.LogAsync(
                   action: "Update",
                   domain: "Inventory",
                   recordId: productInDb.Id,
                   details: $"Updated product: {productInDb.Name} (SKU: {productInDb.Sku})"
               );

                TempData["SuccessMessage"] = "Product updated successfully.";
                return RedirectToAction("Index");
            }
            catch
            {
                TempData["ErrorMessage"] = "There was an error in the updating process, try again later.";
                return RedirectToAction("Index");
            }
        }

        [HttpPost]
        public async Task<IActionResult> ToggleArchive(int id)
        {
            var product = await _context.Products.FindAsync(id);
            if (product == null)
            {
                TempData["ErrorMessage"] = "There was an error in archiving process, try again later.";
                return RedirectToAction("Index");
            }

            product.IsArchived = !product.IsArchived;
            _context.Update(product);
            await _context.SaveChangesAsync();

            string state = product.IsArchived ? "archived" : "unarchived";
            await _auditService.LogAsync(
                action: "Update",
                domain: "Inventory",
                recordId: product.Id,
                details: $"Product {product.Name} (SKU: {product.Sku}) was {state}."
            );

            TempData["SuccessMessage"] = "Changes applied.";
            return RedirectToAction("Index");
        }

        private string GenerateBatchNumber(int productId)
        {
            // Count existing batches for this product
            int batchCount = _context.ProductBatches
                .Count(b => b.ProductId == productId);

            // Increment for the new batch
            int nextBatchNumber = batchCount + 1;

            // Format: B-{ProductId}-{Sequence}-{Date}
            return $"B{productId:D4}-{nextBatchNumber:D3}";
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddStock(InventoryViewModel model)
        {
            // Keep only NewStock validation, remove others
            foreach (var key in ModelState.Keys.ToList())
            {
                if (!key.StartsWith("NewStock"))
                {
                    ModelState.Remove(key);
                }
            }

            var stock = model.NewStock;

            if (!ModelState.IsValid)
            {
                // Collect errors for debugging
                var errors = ModelState
                    .Where(x => x.Value.Errors.Any())
                    .Select(x => new
                    {
                        Field = x.Key,
                        Messages = x.Value.Errors.Select(e => e.ErrorMessage).ToList()
                    })
                    .ToList();

                var detailedErrors = string.Join("; ", errors.Select(e =>
                    $"{e.Field}: {string.Join(", ", e.Messages)}"));

                TempData["ErrorMessage"] = $"Validation failed. Details: {detailedErrors}";
                return RedirectToAction("Index");
            }

            // Ensure product exists
            var product = await _context.Products.FindAsync(stock.ProductId);
            if (product == null)
            {
                TempData["ErrorMessage"] = "Product not found.";
                return RedirectToAction("Index");
            }

            // Create a new batch entry
            var batch = new ProductBatch
            {
                ProductId = stock.ProductId,
                BatchNumber = GenerateBatchNumber(stock.ProductId),
                Quantity = stock.Quantity,
                ExpirationDate = stock.ExpirationDate,
                CreatedAt = DateTime.UtcNow
            };

            _context.ProductBatches.Add(batch);

            // ✅ Just update existing product’s quantity
            product.QuantityOnHand += stock.Quantity;

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Successfully added {stock.Quantity} units to {product.Name}.";
            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> StockOut(InventoryViewModel model)
        {
            try
            {
                var storeId = HttpContext.Session.GetInt32("StoreId");
                if (storeId == null) return RedirectToAction("Index", "Login");

                var stockOut = model.StockOut;

                // Get product
                var product = await _context.Products
                    .Include(p => p.Batches)
                    .FirstOrDefaultAsync(p => p.Id == stockOut.ProductId && p.StoreId == storeId);

                if (product == null)
                {
                    TempData["ErrorMessage"] = "Product not found.";
                    return RedirectToAction("Index");
                }

                // Validate quantity
                if (stockOut.Quantity <= 0)
                {
                    TempData["ErrorMessage"] = "Quantity must be greater than 0.";
                    return RedirectToAction("Index");
                }

                if (stockOut.Quantity > product.QuantityOnHand)
                {
                    TempData["ErrorMessage"] = $"Cannot remove {stockOut.Quantity} items. Only {product.QuantityOnHand} available.";
                    return RedirectToAction("Index");
                }

                // Find batch(es) to remove from (FIFO - oldest first)
                var batchesToDeduct = product.Batches
                    .Where(b => b.Quantity > 0)
                    .OrderBy(b => b.CreatedAt)
                    .ToList();

                int remainingQuantity = stockOut.Quantity;
                string batchNumber = "";

                foreach (var batch in batchesToDeduct)
                {
                    if (remainingQuantity <= 0) break;

                    int deduction = Math.Min(batch.Quantity, remainingQuantity);
                    batch.Quantity -= deduction;
                    remainingQuantity -= deduction;

                    if (string.IsNullOrEmpty(batchNumber))
                        batchNumber = batch.BatchNumber;
                    else
                        batchNumber += $", {batch.BatchNumber}";
                }

                // Update product quantity
                product.QuantityOnHand -= stockOut.Quantity;

                // Create stock out history record
                var stockOutHistory = new StockOutHistory
                {
                    ProductId = stockOut.ProductId,
                    StoreId = storeId.Value,
                    Quantity = stockOut.Quantity,
                    Reason = stockOut.Reason,
                    Notes = string.IsNullOrWhiteSpace(stockOut.Notes) ? "-" : stockOut.Notes, // Default to "-" if empty
                    CreatedAt = DateTime.UtcNow
                };

                _context.StockOutHistories.Add(stockOutHistory);
                await _context.SaveChangesAsync();

                // Log audit
                await _auditService.LogAsync(
                    action: "Update",
                    domain: "Inventory",
                    recordId: product.Id,
                    details: $"Stock out {stockOut.Quantity} units of {product.Name}. Reason: {stockOut.Reason}"
                );

                TempData["SuccessMessage"] = $"Successfully removed {stockOut.Quantity} units from {product.Name}.";
                return RedirectToAction("Index");
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Error: {ex.Message}";
                return RedirectToAction("Index");
            }
        }

        [HttpGet]
        public async Task<IActionResult> GetProductStockOutHistory(int productId, int page = 1, int pageSize = 10)
        {
            var storeId = HttpContext.Session.GetInt32("StoreId");
            if (storeId == null) return Json(new { success = false, message = "Not logged in" });

            // Validate product belongs to store
            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.Id == productId && p.StoreId == storeId);

            if (product == null)
            {
                return Json(new { success = false, message = "Product not found" });
            }

            var query = _context.StockOutHistories
                .Include(s => s.Product)
                .Where(s => s.ProductId == productId && s.StoreId == storeId)
                .OrderByDescending(s => s.CreatedAt);

            var totalCount = await query.CountAsync();
            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(s => new
                {
                    id = s.Id,
                    productName = s.Product.Name,
                    sku = s.Product.Sku,
                    quantity = s.Quantity,
                    reason = s.Reason,
                    notes = s.Notes,
                    date = s.CreatedAt.ToString("yyyy-MM-dd HH:mm"),
                    formattedDate = s.CreatedAt.ToString("MMM dd, yyyy")
                })
                .ToListAsync();

            return Json(new
            {
                success = true,
                items,
                totalCount,
                totalPages = (int)Math.Ceiling((double)totalCount / pageSize),
                currentPage = page,
                productName = product.Name,
                productSku = product.Sku
            });
        }

    }
}
