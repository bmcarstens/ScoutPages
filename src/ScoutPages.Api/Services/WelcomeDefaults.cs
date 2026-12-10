using System.Text.RegularExpressions;
using ScoutPages.Core.Enums;

namespace ScoutPages.Api.Services;

/// <summary>
/// The welcome email a member type gets until the unit writes its own (Admin > Email > Welcome emails): worded for the unit's
/// type (pack, troop or other group) and explaining how that kind of member uses the site. Markdown, with {{name}} and
/// {{unit}} filled in when sent.
/// </summary>
public static class WelcomeDefaults
{
    /// <summary>The words that change with the unit's program.</summary>
    /// <param name="Pack">Youth members who don't get email themselves (their guardians do), as in a pack.</param>
    private sealed record Words(string Youth, string Youths, string Group, string Program, string TopLeader, bool Pack, string Unit);

    private static Words For(OrgType unit)
    {
        var t = UnitTypes.Get(unit);
        var w = t.Words;
        return new(w.Youth, w.Youths, w.Group, w.Program, w.TopLeader, !t.YouthEmail, w.Unit);
    }

    public static WelcomeMessages.Message For(OrgType unit, UserType type)
    {
        var w = For(unit);
        var body = type switch
        {
            UserType.Scout => w.Pack ? PackYouth(w) : Youth(w),
            UserType.UnitAdult => UnitAdult(w),
            UserType.RegisteredLeader => Leader(w),
            UserType.ExternalRegisteredLeader => ExternalLeader(w),
            UserType.ExternalAdult => ExternalAdult(w),
            _ => Common(w),
        };
        var subject = type == UserType.Scout && w.Pack ? "{{name}} is signed up with {{unit}}" : "Welcome to {{unit}}, {{name}}!";
        return new(subject, Unwrap(body), IsDefault: true);
    }

    /// <summary>
    /// Joins the wrapped lines of each paragraph and list item: email Markdown keeps every line break, so the source's
    /// wrapping would show. Blank lines, list items and headings start new lines.
    /// </summary>
    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Unwrap(string text) =>
        Regex.Replace(text.Replace("\r\n", "\n").Trim(), @"(?<!\n)\n(?![ \t]*(?:\n|- |#|$))[ \t]*", " ");

    private const string Approval =
        "If your account still needs a leader's approval, you'll get an email as soon as it's approved. Until then you can sign in and fill in your profile.";

    private static string Help(Words w) => $$$"""
        ## Need help?

        Choose **Help** under your name in the site's menu for short guides to everything you can do. Questions about
        {{{w.Program}}} itself are best asked of your {{{w.TopLeader}}} or any leader.
        """;

    private static string Safety(Words w) => $$$"""
        ## Keeping everyone safe

        {{{Capital(w.Youths)}}} only ever message adults in a group with two registered leaders,
        and email to {{{w.Youths}}} always goes to their parents and guardians too. If anything ever makes you uncomfortable,
        tell a leader or call the Scouts First Helpline at 1-844-726-8871.
        """;

    private static string PackYouth(Words w) => $$$"""
        Hello, and welcome to **{{unit}}**! {{name}} now has an account on our pack's website. We send email for
        Cub Scouts to their parents and guardians, so you'll get messages about pack activities.

        ## Getting started

        - **Link your accounts.** If you haven't signed up yourself, please do, and ask a leader to connect your account to
          {{name}}'s as a parent or guardian. That lets you sign up for events and keep their profile up to date.
        - **Fill in the profile.** Add a photo, any allergies, and the Annual Health and Medical Record (Parts A and B) on
          **Profile**. Only you, {{name}} and the unit's Health Officer can open the health form.
        - **Events.** Open **Events** to see den meetings, pack meetings and outings. Cub Scouts can say they *want to*
          go; a parent or guardian answers **Yes** to sign them up.
        - **Posts.** News and permission requests from the pack appear under **Posts**. Some ask you to confirm you've
          read them or answer a few questions.

        {{{Safety(w)}}}

        {{{Help(w)}}}

        Welcome to the pack!
        """;

    private static string Youth(Words w) => $$$"""
        Hi {{name}}, welcome to **{{unit}}**! This website is where you'll find everything happening in the {{{w.Unit}}}.

        ## What you can do here

        - **Events.** See what's coming up under **Events**. Tap **Want to** or **Interested** to let leaders know, and a
          parent or guardian answers **Yes** to sign you up. Add the events to your phone with **Calendar feed**.
        - **Posts.** News and announcements are under **Posts**. When one asks you to confirm you've read it, tap
          **I have read this** or answer its questions.
        - **Messages.** Chat with your {{{w.Group}}} and leaders under **Messages** (if your unit uses it).
        - **Equipment.** Check out gear for an outing from the event's page, and check it back in afterwards.
        - **Your profile.** Add a photo, your allergies and your health form under **Profile**. Your parents and guardians
          can update it too.

        {{{Approval}}}

        {{{Safety(w)}}}

        {{{Help(w)}}}

        See you at the next meeting!
        """;

    private static string UnitAdult(Words w) => $$$"""
        Hi {{name}}, welcome to **{{unit}}**! This website keeps families up to date with everything happening in the unit.

        ## Getting started

        - **Connect to your {{{w.Youth}}}.** Ask a leader to link your account to your {{{w.Youth}}}'s as their parent or
          guardian. You'll then see them on every event and can update their profile.
        - **Fill in profiles.** On **Profile**, add emergency contacts, allergies and the Annual Health and Medical Record
          for yourself and your {{{w.Youths}}}. Health forms are only seen by you, your {{{w.Youth}}} and the Health Officer.
        - **Sign up for events.** Under **Events**, answer **Yes**, **Want to**, **Interested** or **No** for yourself and
          your {{{w.Youths}}}. Some events ask a few questions or have a cost. Use **Calendar feed** to add events to your
          own calendar.
        - **Read posts.** News, permission requests and surveys are under **Posts**. Some ask you to confirm you've read
          them.
        - **Choose your email.** On **Profile**, choose which automatic emails you get: new events, new posts and
          equipment receipts.

        {{{Approval}}}

        {{{Help(w)}}}

        Thank you for being part of {{{w.Program}}}!
        """;

    private static string Leader(Words w) => $$$"""
        Hi {{name}}, welcome to **{{unit}}**, and thank you for serving as a leader!

        ## What you can do here

        - **Events and posts.** See and RSVP to everything under **Events** and **Posts**, including leader-only items.
        - **Members.** The **Members** directory has contact details, emergency contacts and allergies for the unit's
          members.
        - **Messages.** Start or join channels under **Messages**. Every channel with youth must include two registered
          leaders; you can be one of them.
        - **Email members.** With the User Manager, Content Writer or Event Manager role, you can email the whole unit,
          a {{{w.Group}}} or certain member types from **Email members** under your name. Every email is kept, and the
          Youth Protection Officer can review it.
        - **Invite people.** Use **Invite** to send a sign-up link to new families and leaders.
        - **Roles.** A User Manager can give you roles such as Event Manager, Content Writer, Quartermaster or Health
          Officer. The **Help** pages explain each one.

        ## Youth Protection

        Please keep your Youth Protection training current, and never contact a {{{w.Youth}}} one-on-one: use a channel
        with another leader or copy their parent or guardian. Report concerns to the Scouts First Helpline at
        1-844-726-8871.

        {{{Approval}}}

        {{{Help(w)}}}
        """;

    private static string ExternalLeader(Words w) => $$$"""
        Hi {{name}}, welcome to **{{unit}}**! Thank you for supporting our {{{w.Youths}}}.

        ## What you can do here

        - **Events.** See the events the unit invites you to under **Events**, and RSVP there.
        - **Messages.** You can join message channels with {{{w.Youths}}} and count as one of the two registered adults each
          channel needs.
        - **Your profile.** Keep your contact details and positions (such as merit badge counselor) up to date under **Profile**.

        Please keep your Youth Protection training current and never contact a {{{w.Youth}}} one-on-one.

        {{{Approval}}}

        {{{Help(w)}}}
        """;

    private static string ExternalAdult(Words w) => $$$"""
        Hi {{name}}, welcome to **{{unit}}**!

        ## What you can do here

        - **Events.** See the events you're invited to under **Events** and let us know if you're coming.
        - **Posts.** Read news shared with you under **Posts**.
        - **Emergency contact.** If a family has named you as an emergency contact, you'll be asked to confirm it on your
          **Profile**.
        - **Your email.** Choose which automatic emails you get on your **Profile**.

        {{{Approval}}}

        {{{Help(w)}}}
        """;

    private static string Common(Words w) => $$$"""
        Hi {{name}}, welcome to **{{unit}}**!

        {{{Help(w)}}}
        """;
}
