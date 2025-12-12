namespace MK.Pharmacy.Models
{
    public class DashboardViewModel
    {
        public List<ProductTopViewModel> BestProducts { get; set; } = new List<ProductTopViewModel>();
        public List<CashierTopViewModel> TopCashiers { get; set; } = new List<CashierTopViewModel>();
        public List<PaymentMethodViewModel> PaymentMethods { get; set; } = new List<PaymentMethodViewModel>();
        public List<SalesByDateViewModel> SalesByDate { get; set; } = new List<SalesByDateViewModel>();

        public float TotalSales { get; set; } = 0;
        public int TotalUnits { get; set; } = 0;
        public int NewCustomers { get; set; } = 0;

        public string Range { get; set; } = "this-week";
    }

    public class ProductTopViewModel
    {
        public string Name { get; set; } = string.Empty;
        public int Units { get; set; }
        public float Total { get; set; }
    }

    public class CashierTopViewModel
    {
        public string Name { get; set; } = string.Empty;
        public float Total { get; set; }
    }

    public class PaymentMethodViewModel
    {
        public string Method { get; set; } = String.Empty;
        public float Total { get; set; }
    }

    public class SalesByDateViewModel
    {
        public DateTime Date { get; set; }
        public string DateLabel { get; set; } = string.Empty;
        public float Cash { get; set; } = 0;
        public float Digital { get; set; } = 0;
    }
}
