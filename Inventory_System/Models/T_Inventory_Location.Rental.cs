namespace Inventory_System.Models;

// علاقة المقر المؤجر بالموقع الإداري، موازية لعلاقة المبنى المملوك.
public partial class T_Inventory_Location
{
    #region علاقة المبنى المؤجر بالموقع
    public virtual T_RentalPremise? T_RentalPremise { get; set; }
    #endregion
}
