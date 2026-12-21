using System.ComponentModel.DataAnnotations;
using CoffeePeek.Account.Application.Features.Notifications;

namespace CoffeePeek.AccountService.Controllers.Contracts;

public sealed record RegisterPushDeviceRequest([Required, StringLength(4096, MinimumLength = 1)] string Token, StreakDeviceRegistration? Streak = null);
