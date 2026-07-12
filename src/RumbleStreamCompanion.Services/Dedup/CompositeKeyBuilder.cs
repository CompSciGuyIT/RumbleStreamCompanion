using System.IO.Hashing;
using System.Text;
using RumbleStreamCompanion.Core.Models.RumbleApi;

namespace RumbleStreamCompanion.Services.Dedup;

/// <summary>
/// Builds composite dedup keys for each event type.
/// Keys are strings composed of multiple fields joined by a pipe delimiter.
/// Chat messages include an XxHash32 of the text to distinguish messages
/// from the same user at the same second.
/// </summary>
public static class CompositeKeyBuilder
{
    private const char Separator = '|';

    /// <summary>
    /// Follower key: <c>(username, followed_on)</c>
    /// </summary>
    public static string ForFollower(Follower f)
    {
        return string.Concat("F", Separator.ToString(), f.Username, Separator.ToString(), f.FollowedOn.ToUnixTimeSeconds().ToString());
    }

    /// <summary>
    /// Subscriber key: <c>(username, subscribed_on)</c>
    /// </summary>
    public static string ForSubscriber(Subscriber s)
    {
        return string.Concat("S", Separator.ToString(), s.Username, Separator.ToString(), s.SubscribedOn.ToUnixTimeSeconds().ToString());
    }

    /// <summary>
    /// Gifted sub key: <c>(purchased_by, video_id, total_gifts)</c>.
    /// No timestamp exists for gifted subs. <c>remaining_gifts</c> is excluded
    /// because it changes as gifts are claimed, which would cause false re-emissions.
    /// </summary>
    public static string ForGiftedSub(GiftedSub g)
    {
        return string.Concat("G", Separator.ToString(), g.PurchasedBy, Separator.ToString(), g.VideoId.ToString(), Separator.ToString(), g.TotalGifts.ToString());
    }

    /// <summary>
    /// Rant key: <c>(username, created_on, amount_cents)</c>.
    /// Same user could send multiple rants, but not at the same amount in the same second.
    /// </summary>
    public static string ForRant(Rant r)
    {
        return string.Concat("R", Separator.ToString(), r.Username, Separator.ToString(), r.CreatedOn.ToUnixTimeSeconds().ToString(), Separator.ToString(), r.AmountCents.ToString());
    }

    /// <summary>
    /// Chat message key: <c>(username, created_on, text_hash)</c>.
    /// <c>text_hash</c> is an XxHash32 of the message text to distinguish messages
    /// from the same user at the same second.
    /// </summary>
    public static string ForChatMessage(ChatMessage m)
    {
        var textHash = HashText(m.Text);
        return string.Concat("C", Separator.ToString(), m.Username, Separator.ToString(), m.CreatedOn.ToUnixTimeSeconds().ToString(), Separator.ToString(), textHash.ToString());
    }

    /// <summary>
    /// Computes an XxHash32 of the given text and returns it as an unsigned 32-bit integer.
    /// </summary>
    public static uint HashText(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return XxHash32.HashToUInt32(bytes);
    }
}
