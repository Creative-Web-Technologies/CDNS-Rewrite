using System.Globalization;
using System.Net;
using Cdns.Domain.Entities.AdminPortal;

namespace Cdns.Application.Email;

public static class EmployeeAccountEmailTemplates
{
    public static EmailMessage NewRegistration(User user, string activationKey, string applicationUrl) =>
        Build(
            user,
            "Welcome! Activate Your Account with Your OTP",
            "NewRegistration",
            "We are glad to inform you that your user account has been created for Sri Lanka Customs CDNS account.  Please follow the given instructions to activate your account.",
            "Activate Account",
            "Click Activate Account, enter the six-digit activation code below (valid for 10 minutes), and choose a password.",
            $"{applicationUrl.TrimEnd('/')}/AdminPortalLogin/ActivateLogin/{Uri.EscapeDataString(activationKey)}");

    public static EmailMessage PasswordRecovery(User user, string activationKey, string applicationUrl) =>
        Build(
            user,
            "Password Reset Request",
            "PasswordRecovery",
            "We have received a request to reset the password associated with your Sri Lanka Customs CDNS account. Please follow the given instructions to reset your account.",
            "Reset Password",
            "Click Reset Password, enter the six-digit activation code below (valid for 10 minutes), and choose a new password.",
            $"{applicationUrl.TrimEnd('/')}/AdminPortalLogin/PasswordSetup/{Uri.EscapeDataString(activationKey)}");

    private static EmailMessage Build(
        User user,
        string subject,
        string type,
        string introduction,
        string buttonText,
        string instruction,
        string link)
    {
        var fullName = WebUtility.HtmlEncode(
            $"{user.Employee.FirstName} {user.Employee.LastName}".Trim());
        var activationCode = WebUtility.HtmlEncode(
            user.ActivationCode?.ToString("D6", CultureInfo.InvariantCulture) ?? string.Empty);
        var encodedIntroduction = WebUtility.HtmlEncode(introduction);
        var encodedLink = WebUtility.HtmlEncode(link);
        var encodedButtonText = WebUtility.HtmlEncode(buttonText);
        var encodedInstruction = WebUtility.HtmlEncode(instruction);

        var html = $$"""
<table align="center" role="presentation" cellspacing="0" cellpadding="0" border="0" width="600px" style="width:600px;margin: auto;font-family: 'Lato', Helvetica, Arial, sans-serif;background-color: #ffffff;">

    <tr>
        <td valign="middle" style="padding: 2em 0 0 0;background-color:#ffffff">
            <table cellspacing="0" cellpadding="0" border="0" width="100%">
                <tr>
                    <td align="left" style="text-align:left;padding:0px 40px 0px 40px;font-family: 'Lato', Helvetica, Arial, sans-serif;">
                        <div class="text" style="text-align: left;color: #727272;">
                            <p>Dear {{fullName}}</p>
                            <p>{{encodedIntroduction}}</p>
                            <p>Below are your activation details. </p>
                            <p>&nbsp;</p>
                            <p><b>Your OTP : {{activationCode}}</b></p>
                        </div>
                    </td>
                </tr>
                <tr>
                    <td style="padding: 10px 40px 10px 40px; color: #727272; font-family: 'Lato', Helvetica, Arial, sans-serif;  line-height: 25px;" bgcolor="#ffffff" align="left">
                        <p>{{encodedInstruction}}</p>
                    </td>
                </tr>
                <tr>
                    <td style="padding: 10px 40px 10px 40px;">&nbsp;</td>
                </tr>
                <tr>
                    <td bgcolor="#ffffff" align="center">
                        <table width="100%" cellspacing="0" cellpadding="0" border="0">
                            <tbody>
                                <tr>
                                    <td align="center">
                                        <table border="0" cellspacing="0" cellpadding="0">
                                            <tr>
                                                <td style="cursor: pointer; background: #262ea6; color: #ffffff; font-family: 'Lato', Helvetica, Arial, sans-serif; line-height: 18px; padding: 16px 40px; width: 200px; text-align: center; border-radius: 4px;">
                                                    <a href="{{encodedLink}}" target="_blank" class="link-white" style="color: #ffffff; text-decoration: none;">
                                                        <span class="link-white" style="font-size: 13px; font-weight: 600; color: #ffffff; text-decoration: none;">{{encodedButtonText}}</span>
                                                    </a>
                                                </td>
                                            </tr>
                                            <tr>
                                                <td style="padding: 10px;">&nbsp;</td>
                                            </tr>
                                        </table>
                                    </td>
                                </tr>
                            </tbody>
                        </table>
                    </td>
                </tr>
                <tr>
                    <td bgcolor="#002c47" valign="top" width="750" style="background-size:cover !important; -webkit-background-size:cover !important; background-repeat:none;">
                        <div>
                            <table width="100%" border="0" cellspacing="0" cellpadding="0">
                                <tr>
                                    <td style="padding: 30px 40px 30px 40px; color: #c2c2c2; font-family: 'Lato', Helvetica, Arial, sans-serif; line-height: 22px;" align="center">
                                        <p style="padding: 0px; margin: 0; color: #c2c2c2;">Sri Lanka Customs CDNS Support</p>
                                        <p style="padding: 0px; margin: 0; color: #c2c2c2;">Sri Lanka Customs</p>
                                        <p style="padding: 0px; margin: 0; color: #c2c2c2;">No.40, Main Street, Colombo 11, Sri Lanka</p>
                                        <a href="tel:+9411-5588869" style="color: #c2c2c2; font-size: 12px; text-decoration: none !important;" target="_blank">+94 11 2143434 Ext.7030</a> /
                                        <a href="tel:+9411-5588875" style="color: #c2c2c2; font-size: 12px; text-decoration: none !important;" target="_blank">+94 11 2221602-3 </a> /
                                        <a href="tel:+9411-5588854" style="color: #c2c2c2; font-size: 12px; text-decoration: none !important;" target="_blank">+94 11 2221607 </a> /
                                        <a href="tel:+9411-5588818" style="color: #c2c2c2; font-size: 12px; text-decoration: none !important;" target="_blank">+94 11 2221611</a> <br />
                                        <a href="#" style="color: #c2c2c2; font-size: 12px; text-decoration: none !important;">Fax: +94 11 2446364</a> <br />
                                        <a href="https://dgc@customs.gov.lk" style="color: #c2c2c2; font-size: 12px; text-decoration: none !important;" target="_blank">Email: dgc@customs.gov.lk</a>
                                    </td>
                                </tr>
                            </table>
                        </div>
                    </td>
                </tr>
            </table>
        </td>
    </tr>
</table>
""";

        return new EmailMessage
        {
            Type = type,
            To = [user.Employee.Email ?? user.UserName],
            Subject = subject,
            HtmlBody = html,
            DevelopmentLogNote = $"OTP {activationCode}"
        };
    }
}
