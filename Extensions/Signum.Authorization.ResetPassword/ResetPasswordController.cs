using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Signum.API.Filters;
using Signum.Authorization.AuthToken;
using Signum.Authorization.LoginAttempt;

namespace Signum.Authorization.ResetPassword;

[ValidateModelFilter]
public class ResetPasswordController : ControllerBase
{
    [HttpPost("api/auth/forgotPasswordEmail"), SignumAllowAnonymous]
    public ForgotPasswordResponse ForgotPasswordEmail([Required, FromBody] ForgotPasswordRequest request)
    {
        try
        {
            if (string.IsNullOrEmpty(request.eMail))
                throw new ApplicationException(LoginAuthMessage.EnterYourUserEmail.NiceToString());

            ResetPasswordRequestLogic.SendResetPasswordRequestEmail(request.eMail, UserHostAddress, UserAgent);

            return new ForgotPasswordResponse()
            {
                success = true,
                title = LoginAuthMessage.RequestAccepted.NiceToString(),
                message = AuthServer.AvoidExplicitErrorMessages ? ResetPasswordMessage.IfEmailIsValidWeWillSendYouAnEmailToResetYourPassword.NiceToString()
                    : LoginAuthMessage.WeHaveSentYouAnEmailToResetYourPassword.NiceToString(),
            };
        }
        catch (Exception ex)
        {
            return new ForgotPasswordResponse()
            {
                success = false,
                message = ex.Message,
            };
        }
    }

    public class ForgotPasswordResponse
    { 
        public bool success { get; set; }
        public string message { get; set; }
        public string? title { get; set; }
    }

    [HttpPost("api/auth/resetPassword"), SignumAllowAnonymous]
    public ActionResult<LoginResponse> ResetPassword([Required, FromBody] ResetPasswordRequest request)
    {
        if (string.IsNullOrEmpty(request.newPassword))
            return ModelError("newPassword", LoginAuthMessage.PasswordMustHaveAValue.NiceToString());

        if (LoginAttemptLogic.IsStarted)
        {
            var retryAfter = LoginAttemptLogic.GetAddressFailuresRetryAfter(UserHostAddress);
            if (retryAfter != null)
            {
                LoginAttemptLogic.RecordDelayed(LoginAttemptType.ResetPasswordExecute, null, UserHostAddress, UserAgent);
                return ModelError("newPassword", LoginAttemptLogic.TooManyAttemptsMessage(retryAfter.Value));
            }
        }

        ResetPasswordRequestEntity? rpr;
        string? passwordError;
        try
        {
            rpr = ResetPasswordRequestLogic.ResetPasswordRequestExecute(request.code, request.newPassword, out passwordError);
        }
        catch (Exception e) when (LoginAttemptLogic.IsStarted)
        {
            RecordExecute(null, e is ResetPasswordException ? LoginAttemptResult.InvalidCode : LoginAttemptResult.Error);
            throw;
        }

        if (rpr == null)
            return ModelError("newPassword", passwordError!);

        if (LoginAttemptLogic.IsStarted)
            RecordExecute(rpr.User, LoginAttemptResult.Success);

        return new LoginResponse { userEntity = rpr.User, token = AuthTokenServer.CreateToken(rpr.User), authenticationType = "resetPassword" };
    }

    [HttpPost("api/auth/requestNewLink"), SignumAllowAnonymous]
    public void RequestNewLink([Required, FromBody] string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ApplicationException(ResetPasswordMessage.TheCodeOfYourLinkIsIncorrect.NiceToString());

        ResetPasswordRequestLogic.RequestNewLink(code, UserHostAddress, UserAgent);
    }

    string? UserHostAddress => HttpContext.Connection.RemoteIpAddress?.ToString();
    string? UserAgent => Request.Headers["User-Agent"].FirstOrDefault();

    void RecordExecute(UserEntity? user, LoginAttemptResult result)
    {
        try
        {
            LoginAttemptLogic.Record(LoginAttemptType.ResetPasswordExecute, user?.UserName, user?.ToLite(), result, UserHostAddress, UserAgent);
        }
        catch (Exception ex)
        {
            ex.LogException();
        }
    }

    private BadRequestObjectResult ModelError(string field, string error)
    {
        ModelState.AddModelError(field, error);
        return new BadRequestObjectResult(ModelState);
    }
}
