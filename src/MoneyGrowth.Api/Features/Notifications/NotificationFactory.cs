using System.Text.Json;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.Notifications;

internal static class NotificationFactory
{
    public static Notification CardActivated(UserCard card, DateTimeOffset now)
        => Create(
            card.UserId,
            NotificationType.CardActivated,
            "Card activated",
            "تم تفعيل البطاقة",
            $"Your {card.PlanName} card is now active.",
            $"أصبحت بطاقة {card.PlanName} نشطة الآن.",
            new { cardId = card.Id },
            now);

    public static Notification CardCancelled(UserCard card, DateTimeOffset now)
        => Create(
            card.UserId,
            NotificationType.CardCancelled,
            "Card cancelled",
            "تم إلغاء البطاقة",
            $"Your {card.PlanName} card has been cancelled.",
            $"تم إلغاء بطاقة {card.PlanName}.",
            new { cardId = card.Id },
            now);

    public static Notification RedemptionCompleted(
        Guid userId,
        decimal amount,
        string providerName,
        Guid redemptionId,
        DateTimeOffset now)
        => Create(
            userId,
            NotificationType.RedemptionCompleted,
            "Redemption completed",
            "اكتمل الاسترداد",
            $"A redemption of {amount:0.00} was completed at {providerName}.",
            $"اكتمل استرداد بقيمة {amount:0.00} لدى {providerName}.",
            new { redemptionId, amount, providerName },
            now);

    public static Notification RedemptionReversed(
        Guid userId,
        Guid redemptionId,
        DateTimeOffset now)
        => Create(
            userId,
            NotificationType.RedemptionReversed,
            "Redemption reversed",
            "تم عكس الاسترداد",
            "A previous redemption has been reversed.",
            "تم عكس عملية استرداد سابقة.",
            new { redemptionId },
            now);

    public static Notification CardExpiring(
        UserCard card,
        int thresholdDays,
        DateOnly cairoExpiryDate,
        DateTimeOffset now)
        => Create(
            card.UserId,
            NotificationType.CardExpiring,
            "Card expiring soon",
            "اقترب موعد انتهاء البطاقة",
            $"Your {card.PlanName} card expires on {cairoExpiryDate:yyyy-MM-dd} (Cairo time).",
            $"تنتهي صلاحية بطاقة {card.PlanName} بتاريخ {cairoExpiryDate:yyyy-MM-dd} (بتوقيت القاهرة).",
            new { cardId = card.Id, thresholdDays, expiresOn = cairoExpiryDate },
            now);

    public static Notification CardExpired(
        Guid userId,
        Guid cardId,
        DateTimeOffset now)
        => Create(
            userId,
            NotificationType.CardExpired,
            "Card expired",
            "انتهت صلاحية البطاقة",
            "Your card has expired.",
            "انتهت صلاحية بطاقتك.",
            new { cardId },
            now);

    public static Notification SettlementPaid(
        Guid providerOwnerId,
        Guid settlementId,
        decimal netAmount,
        string providerName,
        DateTimeOffset now)
        => Create(
            providerOwnerId,
            NotificationType.SettlementPaid,
            "Settlement paid",
            "تم دفع التسوية",
            $"The settlement for {providerName} has been paid. Net amount: {netAmount:0.00}.",
            $"تم دفع تسوية {providerName}. صافي المبلغ: {netAmount:0.00}.",
            new { settlementId, netAmount, providerName },
            now);

    private static Notification Create(
        Guid userId,
        NotificationType type,
        string title,
        string titleAr,
        string body,
        string bodyAr,
        object data,
        DateTimeOffset now)
        => new()
        {
            UserId = userId,
            Type = type,
            Title = title,
            TitleAr = titleAr,
            Body = body,
            BodyAr = bodyAr,
            DataJson = JsonSerializer.Serialize(data),
            CreatedAt = now
        };
}
