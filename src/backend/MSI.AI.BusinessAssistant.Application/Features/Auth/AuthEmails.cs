using MSI.AI.BusinessAssistant.Application.Abstractions;

namespace MSI.AI.BusinessAssistant.Application.Features.Auth;

/// <summary>Bilingual (Bangla/English) account emails. Plain text keeps them readable on every phone.</summary>
internal static class AuthEmails
{
    public static EmailMessage VerifyEmail(UserIdentity user, Uri link) => user.Locale == "en"
        ? new EmailMessage(user.Email, "Verify your email",
            $"Hello {user.FullName},\n\nPlease verify your email address by opening this link:\n{link}\n\n" +
            "If you did not create an account, you can ignore this email.")
        : new EmailMessage(user.Email, "আপনার ইমেইল যাচাই করুন",
            $"আসসালামু আলাইকুম {user.FullName},\n\nআপনার ইমেইল যাচাই করতে এই লিংকে যান:\n{link}\n\n" +
            "আপনি যদি অ্যাকাউন্ট না খুলে থাকেন, এই ইমেইলটি উপেক্ষা করুন।");

    public static EmailMessage ResetPassword(UserIdentity user, Uri link) => user.Locale == "en"
        ? new EmailMessage(user.Email, "Reset your password",
            $"Hello {user.FullName},\n\nTo set a new password, open this link:\n{link}\n\n" +
            "If you did not ask for this, ignore this email. Your password stays the same.")
        : new EmailMessage(user.Email, "পাসওয়ার্ড রিসেট করুন",
            $"আসসালামু আলাইকুম {user.FullName},\n\nনতুন পাসওয়ার্ড দিতে এই লিংকে যান:\n{link}\n\n" +
            "আপনি এটা না চাইলে ইমেইলটি উপেক্ষা করুন। আপনার পাসওয়ার্ড বদলাবে না।");
}
