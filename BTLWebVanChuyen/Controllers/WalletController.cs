using BTLWebVanChuyen.Data;
using BTLWebVanChuyen.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BTLWebVanChuyen.Controllers
{
    [Authorize]
    public class WalletController : Controller
    {
        private const decimal MaxTransactionAmount = 100_000_000m;
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        public WalletController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        private async Task<Wallet> GetOrCreateWalletAsync(string userId)
        {
            var wallet = await _context.Wallets
                .Include(w => w.User)
                .FirstOrDefaultAsync(w => w.UserId == userId);

            if (wallet != null) return wallet;

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                wallet = await _context.Wallets
                    .Include(w => w.User)
                    .FirstOrDefaultAsync(w => w.UserId == userId);

                if (wallet == null)
                {
                    wallet = new Wallet
                    {
                        UserId = userId,
                        Balance = 0,
                        LastUpdated = DateTime.Now
                    };
                    _context.Wallets.Add(wallet);
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();
                return wallet;
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                var existing = await _context.Wallets
                    .Include(w => w.User)
                    .FirstOrDefaultAsync(w => w.UserId == userId);
                if (existing != null) return existing;
                throw;
            }
        }

        // Trang xem ví của tôi
        public async Task<IActionResult> Index()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var wallet = await GetOrCreateWalletAsync(user.Id);

            var transactions = await _context.WalletTransactions
                .AsNoTracking()
                .Where(t => t.WalletId == wallet.Id)
                .OrderByDescending(t => t.CreatedAt)
                .ThenByDescending(t => t.Id)
                .ToListAsync();

            ViewBag.Transactions = transactions;
            return View(wallet);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Deposit(decimal amount, string? description)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (amount <= 0 || amount > MaxTransactionAmount)
            {
                TempData["Error"] = "Số tiền nạp phải lớn hơn 0 và không vượt quá 100.000.000 đ.";
                return RedirectToAction(nameof(Index));
            }

            var cleanDescription = string.IsNullOrWhiteSpace(description)
                ? "Nạp tiền vào ví"
                : description.Trim();

            if (cleanDescription.Length > 500)
            {
                TempData["Error"] = "Nội dung giao dịch tối đa 500 ký tự.";
                return RedirectToAction(nameof(Index));
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var wallet = await _context.Wallets.FirstOrDefaultAsync(w => w.UserId == user.Id);
                if (wallet == null)
                {
                    wallet = new Wallet
                    {
                        UserId = user.Id,
                        Balance = 0,
                        LastUpdated = DateTime.Now
                    };
                    _context.Wallets.Add(wallet);
                }

                wallet.Balance += amount;
                wallet.LastUpdated = DateTime.Now;

                _context.WalletTransactions.Add(new WalletTransaction
                {
                    Wallet = wallet,
                    Amount = amount,
                    Type = "DEPOSIT",
                    Description = cleanDescription,
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = $"Nạp thành công {amount:N0} đ vào ví.";
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Số dư ví vừa được cập nhật bởi giao dịch khác. Vui lòng thử lại.";
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Không thể thực hiện nạp tiền. Vui lòng thử lại.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Withdraw(decimal amount, string? description)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (amount <= 0 || amount > MaxTransactionAmount)
            {
                TempData["Error"] = "Số tiền rút phải lớn hơn 0 và không vượt quá 100.000.000 đ.";
                return RedirectToAction(nameof(Index));
            }

            var cleanDescription = string.IsNullOrWhiteSpace(description)
                ? "Rút tiền từ ví"
                : description.Trim();

            if (cleanDescription.Length > 500)
            {
                TempData["Error"] = "Nội dung giao dịch tối đa 500 ký tự.";
                return RedirectToAction(nameof(Index));
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var wallet = await _context.Wallets.FirstOrDefaultAsync(w => w.UserId == user.Id);
                if (wallet == null || wallet.Balance < amount)
                {
                    await transaction.RollbackAsync();
                    TempData["Error"] = "Số dư ví không đủ để thực hiện giao dịch rút tiền.";
                    return RedirectToAction(nameof(Index));
                }

                wallet.Balance -= amount;
                wallet.LastUpdated = DateTime.Now;

                _context.WalletTransactions.Add(new WalletTransaction
                {
                    WalletId = wallet.Id,
                    Amount = -amount,
                    Type = "WITHDRAW",
                    Description = cleanDescription,
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["Message"] = $"Rút thành công {amount:N0} đ khỏi ví.";
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Số dư ví vừa được cập nhật bởi giao dịch khác. Vui lòng thử lại.";
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "Không thể thực hiện rút tiền. Vui lòng thử lại.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
