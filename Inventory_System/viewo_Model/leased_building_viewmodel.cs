using DevExpress.Data.Linq;



using DevExpress.Mvvm;
using DevExpress.Mvvm.DataAnnotations;
using DevExpress.Mvvm.Xpf;
using DevExpress.Xpf.Core;
using Inventory_System.DatabContext;
using Inventory_System.dbContext;
using Inventory_System.Models;
using System.Collections;

using Microsoft.EntityFrameworkCore;
using Inventory_System.converts;
using System.Windows;

namespace Inventory_System.viewo_Model
{
    public class leased_building_viewmodel : ViewModelBase
    {
        EntityInstantFeedbackSource _ItemsSource;
        Cont_maintContext _Context;
        IList _listing;
        public EntityInstantFeedbackSource ItemsSource
        {
            get
            {
                if (_ItemsSource == null)
                {
                    _ItemsSource = new EntityInstantFeedbackSource
                    {
                        KeyExpression = nameof(T_Inventory_Location.In_Location_ID)
                    };
                    DbContextHelper.InitOptions(
                     App.ConnectionString
                 );

                    _ItemsSource.GetQueryable += (sender, e) => {
                        var context = new Cont_maintContext(DbContextHelper.Options);
                        // تعرض القائمة مباني الإيجار التابعة لفرع وموقع الجلسة فقط.
                        e.QueryableSource = context.T_Inventory_Locations
                            .Where(k => k.types == 2 && k.Branch_ID == App.location.Branch_ID
                                && k.Location_ID == App.location.Location_ID && k.Location == App.location.Location)
                            .Include(k => k.T_RentalPremise).OrderBy(k => k.In_Location).AsNoTracking();
                    };
                }
                return _ItemsSource;
            }
        }

        public IList listing
        {
            get
            {
                if (_listing == null && !DevExpress.Mvvm.ViewModelBase.IsInDesignMode)
                {
                    DbContextHelper.InitOptions(
                 App.ConnectionString
             );
                    var context = new Cont_maintContext(DbContextHelper.Options);
                    // قائمة الاقتراحات المستخدمة في شاشة المباني تتبع نطاق الجلسة أيضًا.
                    _listing = context.T_Inventory_Locations.Where(item => item.types == 2
                        && item.Branch_ID == App.location.Branch_ID && item.Location_ID == App.location.Location_ID
                        && item.Location == App.location.Location)
                        .Select(item => new { In_Location_ID = item.In_Location_ID, Build = item.In_Location, Location_ID = item.Location_ID, Location = item.Location }).ToArray();

                }
                return _listing;
            }
        }

        [Command]
        public void DataSourceRefresh(DataSourceRefreshArgs args)
        {
            //MessageBox.Show("ValidateRowDeletion تم استدعاؤها");
            _listing = null;
            ItemsSource.Refresh();
        }

        [Command]
        public void ValidateRow(EditFormRowValidationArgs args)
        {
            var context = ((EditIssueInfo)args.EditOperationContext).DbContext;
            context.SaveChanges();
        }


        [Command]
        public void ValidateRowDeletion(EditFormValidateRowDeletionArgs args)
        {
            var key = Convert.ToInt16( args.Keys.Single());
            DbContextHelper.InitOptions(
                App.ConnectionString
            );
            using var context = new Cont_maintContext(DbContextHelper.Options);
            // التحقق من ارتباط المبني بالمستندات
            // منع الحذف إذا كان المقر مرتبطًا بمستندات أو تأمين أو فواتير أو عقود.
            long? rentalId = context.T_RentalPremises.Where(item => item.In_Location_ID == key
                    && item.Branch_ID == App.location.Branch_ID && item.Location_ID == App.location.Location_ID
                    && item.Location == App.location.Location)
                .Select(item => (long?)item.RentalPremises_ID).FirstOrDefault();
            bool exists =
                rentalId.HasValue && context.T_RentalPremises_Documents.Any(item => item.RentalPremises_ID == rentalId.Value && item.Branch_ID == App.location.Branch_ID && item.Location_ID == App.location.Location_ID && item.Location == App.location.Location) ||
                context.T_RentalPremises_Insucs.Any(x => x.T_RentalPremise.In_Location_ID == key && x.Branch_ID == App.location.Branch_ID && x.Location_ID == App.location.Location_ID && x.Location == App.location.Location) ||
                context.T_RentalPremises_Phones.Any(x => x.T_RentalPremise.In_Location_ID == key && x.Branch_ID == App.location.Branch_ID && x.Location_ID == App.location.Location_ID && x.Location == App.location.Location) ||
                context.T_RentalPremises_Powers.Any(x => x.T_RentalPremise.In_Location_ID == key && x.Branch_ID == App.location.Branch_ID && x.Location_ID == App.location.Location_ID && x.Location == App.location.Location) ||
                context.T_RentalPremises_Serivecs.Any(x => x.T_RentalPremise.In_Location_ID == key && x.Branch_ID == App.location.Branch_ID && x.Location_ID == App.location.Location_ID && x.Location == App.location.Location) ||
                context.T_RentalPremises_Waters.Any(x => x.T_RentalPremise.In_Location_ID == key && x.Branch_ID == App.location.Branch_ID && x.Location_ID == App.location.Location_ID && x.Location == App.location.Location) ||
                context.T_RentalPremises_Contrects.Any(x => x.T_RentalPremise.In_Location_ID == key && x.Branch_ID == App.location.Branch_ID && x.Location_ID == App.location.Location_ID && x.Location == App.location.Location) ||
                context.T_Phones_Buildings.Any(x => x.T_Inventory_Location.In_Location_ID == key && x.T_Inventory_Location.Branch_ID == App.location.Branch_ID && x.T_Inventory_Location.Location_ID == App.location.Location_ID && x.T_Inventory_Location.Location == App.location.Location) ||
                context.T_Furnitures.Any(x => x.T_Inventory_Location.In_Location_ID == key && x.Branch_ID == App.location.Branch_ID && x.Location_ID == App.location.Location_ID && x.Location == App.location.Location);
            if (exists)
            {
                ApplicationThemeHelper.ApplicationThemeName = "Win11Light";

                ThemedMessageBox.Show(
                    null,
                    title: "منظومة الحصر",
                    text: "لا يمكن حذف المبني، لأنه مرتبط ببيانات أخرى.",
                    messageBoxButtons: MessageBoxButton.OK,
                    defaultButton: MessageBoxResult.OK,
                    icon: MessageBoxImage.Error,
                    true);

                ApplicationThemeHelper.ApplicationThemeName = "None";

                return;
            }
            // تأكيد الحذف
            ApplicationThemeHelper.ApplicationThemeName = "Win11Light";

            var result = ThemedMessageBox.Show(
                null,
                title: "منظومة الحصر",
                text: "هل أنت متأكد من حذف المبني؟",
                messageBoxButtons: MessageBoxButton.YesNo,
                defaultButton: MessageBoxResult.No,
                icon: MessageBoxImage.Question,
                true);

            if (result != MessageBoxResult.Yes)
            {
                ApplicationThemeHelper.ApplicationThemeName = "None";
                return;
            }
            // تنفيذ الحذف
            var item = new T_Inventory_Location
            {
                In_Location_ID = key
                ,
                Location = App.location.Location,
                Branch_ID = App.location.Branch_ID,
                Location_ID = App.location.Location_ID
            };
           
            context.Entry(item).State = EntityState.Deleted;

            context.SaveChanges();
            App._listrentalbuilding.Remove(App._listrentalbuilding.SingleOrDefault(k => k.In_Location_ID == key));

            ThemedMessageBox.Show(
                null,
                title: "منظومة الحصر",
                text: "تم حذف المبني بنجاح.",
                messageBoxButtons: MessageBoxButton.OK,
                defaultButton: MessageBoxResult.OK,
                icon: MessageBoxImage.Information,
                true);
            ApplicationThemeHelper.ApplicationThemeName = "None";

        }

    }

}
