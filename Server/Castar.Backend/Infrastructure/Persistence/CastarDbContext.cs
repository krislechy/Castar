using Castar.Backend.Persistence.Configurations;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Persistence
{
    public sealed class CastarDbContext : DbContext
    {
        public CastarDbContext(DbContextOptions<CastarDbContext> options) : base(options)
        {
        }

        public const string ReceiptKey = "ReceiptKey";
        public const string ReceiptIndex = "UX_Purchases_ReceiptKey";
        public const string MessageIdField = "_messageId";
        public const string LineNumber = "LineNumber";
        public DbSet<User> Users => Set<User>();
        public DbSet<Purchase> Purchases => Set<Purchase>();
        public DbSet<PurchaseAdjustment> PurchaseAdjustments => Set<PurchaseAdjustment>();
        public DbSet<RecurringPurchase> RecurringPurchases => Set<RecurringPurchase>();
        public DbSet<Item> Items => Set<Item>();
        public DbSet<ItemCategoryHistory> ItemCategoryHistory => Set<ItemCategoryHistory>();
        public DbSet<Income> Incomes => Set<Income>();
        public DbSet<IncomeCategoryHistory> IncomeCategoryHistory => Set<IncomeCategoryHistory>();
        public DbSet<BudgetCategory> BudgetCategories => Set<BudgetCategory>();
        public DbSet<ExchangeRateEntry> ExchangeRates => Set<ExchangeRateEntry>();
        public DbSet<QueuedReceipt> QueuedReceipts => Set<QueuedReceipt>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new UserConfiguration());
            modelBuilder.ApplyConfiguration(new BudgetCategoryConfiguration());
            modelBuilder.ApplyConfiguration(new PurchaseConfiguration());
            modelBuilder.ApplyConfiguration(new PurchaseAdjustmentConfiguration());
            modelBuilder.ApplyConfiguration(new RecurringPurchaseConfiguration());
            modelBuilder.ApplyConfiguration(new ItemConfiguration());
            modelBuilder.ApplyConfiguration(new ItemCategoryHistoryConfiguration());
            modelBuilder.ApplyConfiguration(new IncomeConfiguration());
            modelBuilder.ApplyConfiguration(new IncomeCategoryHistoryConfiguration());
            modelBuilder.ApplyConfiguration(new ExchangeRateEntryConfiguration());
            modelBuilder.ApplyConfiguration(new QueuedReceiptConfiguration());
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            StampChanges();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default)
        {
            StampChanges();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void StampChanges()
        {
            var now = DateTime.UtcNow;
            foreach (var entry in ChangeTracker.Entries<BaseDbModel>())
            {
                if (entry.State == EntityState.Added)
                {
                    entry.Property(x => x.CreatedOn).CurrentValue = now;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entry.Property(x => x.ModifiedOn).CurrentValue = now;
                }
            }

            foreach (var entry in ChangeTracker.Entries<Purchase>())
            {
                var purchase = entry.Entity;
                if (entry.State == EntityState.Added && purchase.RateDate is null || entry.Property(x => x.AddedOn)
                    .IsModified)
                {
                    purchase.RateDate = purchase.ReceiptDate ?? (purchase.AddedOn is { } date ? BudgetTime.BelgradeDate(date) : null);
                }
            }

            foreach (var entry in ChangeTracker.Entries<Income>())
            {
                if (entry.State == EntityState.Added && entry.Entity.RateDate is null || entry.Property(x => x.AddedOn)
                    .IsModified)
                {
                    entry.Entity.RateDate = BudgetTime.BelgradeDate(entry.Entity.AddedOn);
                }
            }
        }
    }
}
