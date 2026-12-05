namespace Inventory_System.Models;

// يربط سجل المبنى المؤجر ببيانات اسمه وعنوانه في سجل المواقع.
public partial class T_RentalPremise
{
    #region علاقة بيانات المبنى المؤجر
    public virtual T_Inventory_Location? T_Inventory_Location { get; set; }
    #endregion
}
