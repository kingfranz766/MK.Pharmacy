namespace MK.Pharmacy.Models
{
    public class SalesViewModel
    {
        public List<Sale> Sales { get; set; } = new();
        public List<Product> Products { get; set; } = new();

        public Product EditedProduct { get; set; } = new();
        public float SalesRevenue { get; set; }
        public List<SalesByBrandDto> SalesByBrand { get; set; } = new();
        public string SelectedRange { get; set; } = "all";
        public int SalesOrders { get; set; }
        public int ProductsPriced { get; set; }
    }

    public class SalesByBrandDto
    {
        public string BrandName { get; set; } = string.Empty;
        public float TotalRevenue { get; set; }
        public float Percentage { get; set; }
    }
}
