using System.Globalization;
using System.Net;
using System.Text;
using LumeraBackend.Models;

namespace LumeraBackend.Services;

public static class EmailTemplates
{
    private const string Ink = "#5c4545";
    private const string Soft = "#8f7878";
    private const string Rose = "#c69a9a";
    private const string Line = "#f0dedb";
    private const string Paper = "#fffaf9";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-GB");

    public static EmailMessage OrderConfirmation(Order order, string frontendUrl, TimeZoneInfo timeZone)
    {
        string date = FormatDate(order.CreatedAt, timeZone);
        string accountLink = order.CustomerId != null
            ? $"{frontendUrl}/account.html#order-{order.Id}"
            : "";

        var html = new StringBuilder();

        html.Append(Heading("Thank you for your order", $"Order #{order.Id} · {Encode(date)}"));
        html.Append(Paragraph($"Dear {Encode(order.CustomerName)}, we have received your order and will let you know as soon as it is on its way."));
        html.Append(ItemsTable(order));
        html.Append(Totals(order));
        html.Append(InfoBlock("Delivery details", new[]
        {
            Encode(order.CustomerName),
            Encode(order.Address),
            Encode(order.Email)
        }));

        if (!string.IsNullOrWhiteSpace(order.PaymentMethod))
        {
            html.Append(InfoBlock("Payment", new[] { Encode(order.PaymentMethod) }));
        }

        if (accountLink != "")
        {
            html.Append(Button("View your order", accountLink));
        }

        var text = new StringBuilder();

        text.AppendLine($"Thank you for your order, {order.CustomerName}.");
        text.AppendLine($"Order #{order.Id} · {date}");
        text.AppendLine();

        foreach (OrderItem item in order.Items)
        {
            text.AppendLine($"{item.Quantity} x {item.ProductName} — {Money(item.Price * item.Quantity)}");
        }

        text.AppendLine();
        text.AppendLine(TotalsText(order));
        text.AppendLine();
        text.AppendLine($"Delivery: {order.CustomerName}, {order.Address}");

        if (!string.IsNullOrWhiteSpace(order.PaymentMethod))
        {
            text.AppendLine($"Payment: {order.PaymentMethod}");
        }

        if (accountLink != "")
        {
            text.AppendLine($"View your order: {accountLink}");
        }

        return new EmailMessage
        {
            To = order.Email,
            Subject = $"Your LUMÉRA BEAUTY order #{order.Id}",
            HtmlBody = Layout(html.ToString()),
            TextBody = text.ToString()
        };
    }

    public static EmailMessage? OrderStatusChanged(Order order, string frontendUrl)
    {
        (string title, string message)? content = order.Status switch
        {
            "Processing" => ("Your order is being prepared", "Good news: we are now preparing your order."),
            "Completed" => ("Your order is complete", "Your order has been completed. We hope you love your new favourites."),
            "Cancelled" => ("Your order has been cancelled", "Your order has been cancelled. If you did not expect this, please reply to this email."),
            _ => null
        };

        if (content == null)
        {
            return null;
        }

        string accountLink = order.CustomerId != null
            ? $"{frontendUrl}/account.html#order-{order.Id}"
            : "";

        var html = new StringBuilder();

        html.Append(Heading(content.Value.title, $"Order #{order.Id}"));
        html.Append(Paragraph($"Dear {Encode(order.CustomerName)}, {Encode(content.Value.message)}"));
        html.Append(ItemsTable(order));
        html.Append(Totals(order));

        if (accountLink != "")
        {
            html.Append(Button("View your order", accountLink));
        }

        string text =
            $"{content.Value.title}\n\nDear {order.CustomerName}, {content.Value.message}\n\n" +
            $"Order #{order.Id}\n{TotalsText(order)}" +
            (accountLink != "" ? $"\n\nView your order: {accountLink}" : "");

        return new EmailMessage
        {
            To = order.Email,
            Subject = $"Order #{order.Id}: {content.Value.title}",
            HtmlBody = Layout(html.ToString()),
            TextBody = text
        };
    }

    public static EmailMessage PasswordReset(Customer customer, string resetLink, int validMinutes)
    {
        string html =
            Heading("Reset your password", "LUMÉRA BEAUTY account") +
            Paragraph($"Dear {Encode(customer.FullName)}, we received a request to reset the password for your account.") +
            Button("Choose a new password", resetLink) +
            Paragraph($"This link can be used once and expires in {validMinutes} minutes. If you did not ask for a new password, you can ignore this email and your password will stay the same.");

        string text =
            $"Dear {customer.FullName},\n\nWe received a request to reset your LUMÉRA BEAUTY password.\n" +
            $"Choose a new password here: {resetLink}\n\n" +
            $"The link can be used once and expires in {validMinutes} minutes. " +
            "If you did not ask for this, you can ignore this email.";

        return new EmailMessage
        {
            To = customer.Email,
            Subject = "Reset your LUMÉRA BEAUTY password",
            HtmlBody = Layout(html),
            TextBody = text
        };
    }

    public static EmailMessage ContactMessage(string inbox, string fullName, string email, string subject, string message)
    {
        string html =
            Heading("New message from the website", Encode(subject)) +
            InfoBlock("From", new[] { Encode(fullName), Encode(email) }) +
            $"<div style=\"margin:24px 0;padding:18px 20px;background:{Paper};border:1px solid {Line};white-space:pre-wrap;color:{Ink};font-size:15px;line-height:1.6;\">{Encode(message)}</div>" +
            Paragraph("Reply to this email to answer the customer directly.");

        return new EmailMessage
        {
            To = inbox,
            ReplyTo = email,
            Subject = $"Contact form: {subject}",
            HtmlBody = Layout(html),
            TextBody = $"From: {fullName} <{email}>\nSubject: {subject}\n\n{message}"
        };
    }

    public static EmailMessage ContactAcknowledgement(string fullName, string email, string subject)
    {
        string html =
            Heading("We received your message", Encode(subject)) +
            Paragraph($"Dear {Encode(fullName)}, thank you for contacting LUMÉRA BEAUTY. We have received your message and will reply to this email address.");

        return new EmailMessage
        {
            To = email,
            Subject = "We received your message",
            HtmlBody = Layout(html),
            TextBody = $"Dear {fullName},\n\nThank you for contacting LUMÉRA BEAUTY. We have received your message about \"{subject}\" and will reply to this email address."
        };
    }

    private static string Layout(string content)
    {
        return
            "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"></head>" +
            $"<body style=\"margin:0;padding:0;background:{Paper};\">" +
            $"<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"background:{Paper};padding:32px 12px;\"><tr><td align=\"center\">" +
            $"<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:600px;background:#ffffff;border:1px solid {Line};font-family:Georgia,'Times New Roman',serif;\">" +
            $"<tr><td style=\"padding:30px 36px;border-bottom:1px solid {Line};text-align:center;\">" +
            $"<span style=\"font-size:24px;letter-spacing:6px;color:{Ink};\">LUMÉRA</span> " +
            $"<span style=\"font-size:24px;letter-spacing:6px;color:{Rose};\">BEAUTY</span></td></tr>" +
            $"<tr><td style=\"padding:32px 36px;font-family:Helvetica,Arial,sans-serif;color:{Ink};\">{content}</td></tr>" +
            $"<tr><td style=\"padding:22px 36px;border-top:1px solid {Line};text-align:center;font-family:Helvetica,Arial,sans-serif;font-size:12px;color:{Soft};\">© {DateTime.UtcNow.Year} LUMÉRA BEAUTY</td></tr>" +
            "</table></td></tr></table></body></html>";
    }

    private static string Heading(string title, string subtitle)
    {
        return
            $"<h1 style=\"margin:0 0 6px;font-family:Georgia,'Times New Roman',serif;font-weight:normal;font-size:28px;color:{Ink};\">{Encode(title)}</h1>" +
            $"<p style=\"margin:0 0 22px;font-size:13px;letter-spacing:1px;color:{Soft};\">{subtitle}</p>";
    }

    private static string Paragraph(string content)
    {
        return $"<p style=\"margin:0 0 18px;font-size:15px;line-height:1.6;color:{Ink};\">{content}</p>";
    }

    private static string Button(string label, string url)
    {
        return
            $"<p style=\"margin:28px 0;\"><a href=\"{Encode(url)}\" style=\"display:inline-block;padding:14px 30px;background:{Rose};color:#ffffff;text-decoration:none;font-size:13px;letter-spacing:2px;text-transform:uppercase;\">{Encode(label)}</a></p>";
    }

    private static string InfoBlock(string title, IEnumerable<string> lines)
    {
        return
            $"<p style=\"margin:22px 0 6px;font-size:11px;letter-spacing:2px;text-transform:uppercase;color:{Rose};\">{Encode(title)}</p>" +
            $"<p style=\"margin:0;font-size:14px;line-height:1.6;color:{Ink};\">{string.Join("<br>", lines)}</p>";
    }

    private static string ItemsTable(Order order)
    {
        var rows = new StringBuilder();

        foreach (OrderItem item in order.Items)
        {
            rows.Append(
                $"<tr><td style=\"padding:12px 0;border-bottom:1px solid {Line};font-size:14px;color:{Ink};\">{Encode(item.ProductName)}<br>" +
                $"<span style=\"color:{Soft};font-size:12px;\">{Money(item.Price)} × {item.Quantity}</span></td>" +
                $"<td style=\"padding:12px 0;border-bottom:1px solid {Line};font-size:14px;color:{Ink};text-align:right;white-space:nowrap;\">{Money(item.Price * item.Quantity)}</td></tr>"
            );
        }

        return $"<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"margin:8px 0 0;border-top:1px solid {Line};\">{rows}</table>";
    }

    private static string Totals(Order order)
    {
        var rows = new StringBuilder();

        if (order.HasPriceBreakdown)
        {
            rows.Append(TotalRow("Subtotal", Money(order.Subtotal)));

            if (order.Discount > 0)
            {
                string label = string.IsNullOrWhiteSpace(order.PromoCode) ? "Discount" : $"Discount ({Encode(order.PromoCode)})";
                rows.Append(TotalRow(label, "−" + Money(order.Discount)));
            }

            rows.Append(TotalRow("Shipping", order.ShippingCost == 0 ? "Free" : Money(order.ShippingCost)));
        }

        rows.Append(
            $"<tr><td style=\"padding:12px 0 0;font-family:Georgia,'Times New Roman',serif;font-size:19px;color:{Ink};\">Total</td>" +
            $"<td style=\"padding:12px 0 0;font-family:Georgia,'Times New Roman',serif;font-size:19px;color:{Ink};text-align:right;\">{Money(order.Total)}</td></tr>"
        );

        return $"<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"margin:14px 0 8px;\">{rows}</table>";
    }

    private static string TotalRow(string label, string value)
    {
        return
            $"<tr><td style=\"padding:4px 0;font-size:14px;color:{Soft};\">{label}</td>" +
            $"<td style=\"padding:4px 0;font-size:14px;color:{Ink};text-align:right;\">{value}</td></tr>";
    }

    private static string TotalsText(Order order)
    {
        var lines = new List<string>();

        if (order.HasPriceBreakdown)
        {
            lines.Add($"Subtotal: {Money(order.Subtotal)}");

            if (order.Discount > 0)
            {
                lines.Add($"Discount{(string.IsNullOrWhiteSpace(order.PromoCode) ? "" : $" ({order.PromoCode})")}: -{Money(order.Discount)}");
            }

            lines.Add($"Shipping: {(order.ShippingCost == 0 ? "Free" : Money(order.ShippingCost))}");
        }

        lines.Add($"Total: {Money(order.Total)}");

        return string.Join("\n", lines);
    }

    private static string FormatDate(DateTime utc, TimeZoneInfo timeZone)
    {
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), timeZone);
        return local.ToString("d MMMM yyyy, HH:mm", Culture);
    }

    public static string Money(decimal amount)
    {
        return "₾" + (amount == decimal.Truncate(amount)
            ? amount.ToString("0", CultureInfo.InvariantCulture)
            : amount.ToString("0.00", CultureInfo.InvariantCulture));
    }

    private static string Encode(string? value)
    {
        return WebUtility.HtmlEncode(value ?? "");
    }
}
