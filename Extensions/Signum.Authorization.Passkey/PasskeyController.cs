using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.AspNetCore.Mvc;
using Signum.API.Filters;
using Signum.Authorization.AuthToken;
using Signum.Authorization.LoginAttempt;
using Signum.Authorization.Rules;
using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Signum.Authorization.Passkey;

[ValidateModelFilter]
public class PasskeyController : ControllerBase
{
    static List<PasskeyTS> GetMyPasskeys()
    {
        var user = CurrentUser();

        using (AuthLogic.Disable())
        {
            return Database.Query<PasskeyEntity>()
                .Where(p => p.User.Is(user))
                .OrderBy(p => p.CreationDate)
                .Select(p => new { p.CredentialId, Lite = p.ToLite(), p.Name, p.CreationDate, p.CreatedFromUserHostAddress, p.CreatedFromUserAgent, p.LastUsed, p.IsBackedUp })
                .ToList()
                .Select(p => new PasskeyTS
                {
                    passkey = p.Lite,
                    credentialId = Base64Url.EncodeToString(p.CredentialId),
                    name = p.Name,
                    creationDate = p.CreationDate,
                    createdFromUserHostAddress = p.CreatedFromUserHostAddress,
                    createdFromUserAgent = p.CreatedFromUserAgent,
                    lastUsed = p.LastUsed,
                    isBackedUp = p.IsBackedUp,
                })
                .ToList();
        }
    }

    [HttpGet("api/passkey/state")]
    public PasskeyStateTS GetState()
    {
        var user = CurrentUser();

        using (AuthLogic.Disable())
        {
            var userEntity = user.Retrieve();

            return new PasskeyStateTS
            {
                canHavePasskey = PasskeyLogic.CanHavePasskey(userEntity),
                requiresPassword = userEntity.PasswordHash != null,
                rpId = PasskeyServer.GetConfiguration(HttpContext).RPID,
                passkeys = GetMyPasskeys(),
            };
        }
    }

    /// <summary>Adding a passkey is like setting a new password, so the current one is required: a stolen session is not enough.</summary>
    [HttpPost("api/passkey/registrationOptions")]
    public ActionResult<PasskeyOptionsResponse> RegistrationOptions([FromBody] PasskeyRegistrationOptionsRequest? request)
    {
        var user = CurrentUser();

        using (AuthLogic.Disable())
        {
            var userEntity = user.Retrieve();

            if (!PasskeyLogic.CanHavePasskey(userEntity))
                throw new ApplicationException(PasskeyMessage.TheUser0CanNotUsePasskeys.NiceToString(userEntity));

            var passwordError = ValidatePassword(userEntity, request?.password);
            if (passwordError != null)
            {
                ModelState.AddModelError("password", passwordError);
                return new BadRequestObjectResult(ModelState);
            }

            var existing = Database.Query<PasskeyEntity>().Where(p => p.User.Is(user)).Select(p => p.CredentialId).ToList();

            if (existing.Count >= PasskeyLogic.MaxPasskeysPerUser)
                throw new ApplicationException(PasskeyMessage.YouCanNotHaveMoreThan0Passkeys.NiceToString(PasskeyLogic.MaxPasskeysPerUser));

            var parameters = new RequestNewCredentialParams
            {
                User = new Fido2User
                {
                    Id = PasskeyLogic.UserHandle(user),
                    Name = userEntity.UserName,
                    DisplayName = userEntity.UserName,
                },
                ExcludeCredentials = existing.Select(id => new PublicKeyCredentialDescriptor(id)).ToList(),
                AuthenticatorSelection = new AuthenticatorSelection
                {
                    ResidentKey = ResidentKeyRequirement.Required,
                    UserVerification = UserVerificationRequirement.Required,
                },
                AttestationPreference = AttestationConveyancePreference.None,
            };

            PasskeyLogic.CustomizeRegistration?.Invoke(userEntity, parameters);

            var options = GetFido2().RequestNewCredential(parameters);

            return ToResponse(PasskeyPurpose.Register, options.ToJson(), user);
        }
    }

    [HttpPost("api/passkey/register")]
    public async Task<PasskeyTS> Register([Required, FromBody] PasskeyRegisterRequest request)
    {
        var user = CurrentUser();

        var state = PasskeyServer.Unprotect(request.state, PasskeyPurpose.Register);
        if (state.UserId != user.Id.ToString())
            throw new ApplicationException(PasskeyMessage.ThePasskeyRequestHasExpiredPleaseTryAgain.NiceToString());

        RegisteredPublicKeyCredential credential;
        try
        {
            credential = await GetFido2().MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = JsonSerializer.Deserialize<AuthenticatorAttestationRawResponse>(request.credentialJson)!,
                OriginalOptions = CredentialCreateOptions.FromJson(state.OptionsJson),
                IsCredentialIdUniqueToUserCallback = (args, ct) => Task.FromResult(PasskeyLogic.FindByCredentialId(args.CredentialId) == null),
            });
        }
        catch (Exception e) when (e is Fido2VerificationException || e is JsonException)
        {
            e.LogException();
            throw new ApplicationException(PasskeyMessage.ThePasskeyIsNotValid.NiceToString());
        }

        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<PasskeyEntity>())
        {
            var passkey = new PasskeyEntity
            {
                User = user,
                Name = request.name?.Trim().TryStart(100).DefaultToNull() ?? typeof(PasskeyEntity).NiceName(),
                CredentialId = credential.Id,
                PublicKey = credential.PublicKey,
                SignCount = credential.SignCount,
                AaGuid = credential.AaGuid,
                Transports = credential.Transports == null ? null : string.Join(",", credential.Transports).TryStart(100).DefaultToNull(),
                IsBackupEligible = credential.IsBackupEligible,
                IsBackedUp = credential.IsBackedUp,
                CreationDate = Clock.Now,
                CreatedFromUserHostAddress = HttpContext.Connection.RemoteIpAddress?.ToString().TryStart(100),
                CreatedFromUserAgent = Request.Headers["User-Agent"].FirstOrDefault()?.TryStart(300).DefaultToNull(),
            };

            // The client tells the authenticator to forget it (signalUnknownCredential)
            var error = PasskeyLogic.ValidatePasskey(user.Retrieve(), passkey);
            if (error != null)
                throw new ApplicationException(error);

            passkey.Save();

            return new PasskeyTS
            {
                passkey = passkey.ToLite(),
                credentialId = Base64Url.EncodeToString(passkey.CredentialId),
                name = passkey.Name,
                creationDate = passkey.CreationDate,
                createdFromUserHostAddress = passkey.CreatedFromUserHostAddress,
                createdFromUserAgent = passkey.CreatedFromUserAgent,
                lastUsed = passkey.LastUsed,
                isBackedUp = passkey.IsBackedUp,
            };
        }
    }

    [HttpPost("api/passkey/remove")]
    public void Remove([Required, FromBody] Lite<PasskeyEntity> passkey)
    {
        var user = CurrentUser();

        using (AuthLogic.Disable())
        {
            var entity = Database.Query<PasskeyEntity>().SingleEx(p => p.Is(passkey) && p.User.Is(user));

            entity.Delete(PasskeyOperation.Delete);
        }
    }

    [HttpPost("api/passkey/loginOptions"), SignumAllowAnonymous]
    public PasskeyOptionsResponse LoginOptions()
    {
        AssertNotDelayed();

        var options = GetFido2().GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [],
            UserVerification = UserVerificationRequirement.Required,
        });

        return ToResponse(PasskeyPurpose.Login, options.ToJson(), null);
    }

    [HttpPost("api/passkey/login"), SignumAllowAnonymous]
    public async Task<LoginResponse> Login([Required, FromBody] PasskeyLoginRequest request)
    {
        AssertNotDelayed();

        var state = PasskeyServer.Unprotect(request.state, PasskeyPurpose.Login);

        AuthenticatorAssertionRawResponse assertion;
        try
        {
            assertion = JsonSerializer.Deserialize<AuthenticatorAssertionRawResponse>(request.credentialJson)!;
        }
        catch (JsonException)
        {
            throw Failed(null, LoginAttemptResult.InvalidCode);
        }

        var passkey = PasskeyLogic.FindByCredentialId(assertion.RawId);
        if (passkey == null)
        {
            Record(null, LoginAttemptResult.InvalidCode);

            // Its own type, so the client can tell the authenticator to forget this passkey (signalUnknownCredential).
            // It says nothing new to the caller: only who holds the passkey can ask about it.
            // The authenticator may ignore that signal (Windows Hello), so the message tells the user to remove it.
            throw new UnknownPasskeyException(PasskeyMessage.ThisPasskeyIsNoLongerRegisteredHereRemoveItFromYourDeviceOrPasswordManager.NiceToString());
        }

        UserEntity user;
        using (AuthLogic.Disable())
            user = passkey.User.Retrieve();

        VerifyAssertionResult result;
        try
        {
            var userHandle = PasskeyLogic.UserHandle(passkey.User);

            result = await GetFido2().MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = assertion,
                OriginalOptions = AssertionOptions.FromJson(state.OptionsJson),
                StoredPublicKey = passkey.PublicKey,
                StoredSignatureCounter = (uint)passkey.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (args, ct) => Task.FromResult(args.UserHandle.AsSpan().SequenceEqual(userHandle)),
            });
        }
        catch (Fido2VerificationException e)
        {
            e.LogException();
            throw Failed(user, LoginAttemptResult.InvalidCode);
        }

        if (user.State != UserState.Active)
            throw Failed(user, LoginAttemptResult.UserLocked, LoginAuthMessage.User0IsDeactivated.NiceToString(user.UserName));

        if (!PasskeyLogic.CanHavePasskey(user))
            throw Failed(user, LoginAttemptResult.NoLocalPassword, PasskeyMessage.TheUser0CanNotUsePasskeys.NiceToString(user.UserName));

        passkey.SignCount = result.SignCount;
        passkey.IsBackedUp = result.IsBackedUp;

        // Not deleted: it works again if the rule changes back
        var error = PasskeyLogic.ValidatePasskey(user, passkey);
        if (error != null)
            throw Failed(user, LoginAttemptResult.UserLocked, error);

        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<PasskeyEntity>())
        {
            passkey.LastUsed = Clock.Now;
            passkey.Save();

            AuthLogic.OnUserLogingIn(user, "Passkey");
        }

        Record(user, LoginAttemptResult.Success);

        AuthServer.OnUserPreLogin(ControllerContext, user);

        AuthServer.AddUserSession(ControllerContext, user);

        user.FillTypeConditions();

        return new LoginResponse { userEntity = user, token = AuthTokenServer.CreateToken(user), authenticationType = "passkey" };
    }

    string? ValidatePassword(UserEntity user, string? password)
    {
        if (user.PasswordHash == null)
            return null;

        if (string.IsNullOrEmpty(password))
            return LoginAuthMessage.PasswordMustHaveAValue.NiceToString();

        if (LoginAttemptLogic.IsStarted)
        {
            var retryAfter = LoginAttemptLogic.GetLoginRetryAfter(user.UserName, UserHostAddress);
            if (retryAfter != null)
            {
                LoginAttemptLogic.RecordDelayed(LoginAttemptType.Login, user.UserName, UserHostAddress, UserAgent);
                return LoginAttemptLogic.TooManyAttemptsMessage(retryAfter.Value);
            }
        }

        if (PasswordEncoding.HashPassword(user.UserName, password).SequenceEqual(user.PasswordHash) ||
            PasswordEncoding.HashPasswordAlternatives(user.UserName, password).Any(hash => hash.SequenceEqual(user.PasswordHash)))
            return null;

        if (LoginAttemptLogic.IsStarted)
            LoginAttemptLogic.Record(LoginAttemptType.Login, user.UserName, user.ToLite(), LoginAttemptResult.WrongPassword, UserHostAddress, UserAgent);

        return LoginAuthMessage.InvalidPassword.NiceToString();
    }

    Fido2 GetFido2() => new Fido2(PasskeyServer.GetConfiguration(HttpContext));

    static Lite<UserEntity> CurrentUser()
    {
        if (!AuthLogic.IsLogged())
            throw new UnauthorizedAccessException(LoginAuthMessage.NotUserLogged.NiceToString());

        return UserEntity.Current;
    }

    static PasskeyOptionsResponse ToResponse(PasskeyPurpose purpose, string optionsJson, Lite<UserEntity>? user) => new PasskeyOptionsResponse
    {
        optionsJson = optionsJson,
        state = PasskeyServer.Protect(new PasskeyState
        {
            Purpose = purpose,
            OptionsJson = optionsJson,
            Expires = Clock.Now.ToUniversalTime().Add(PasskeyServer.ChallengeValidity),
            UserId = user?.Id.ToString(),
        }),
    };

    string? UserHostAddress => HttpContext.Connection.RemoteIpAddress?.ToString();
    string? UserAgent => Request.Headers["User-Agent"].FirstOrDefault();

    void AssertNotDelayed()
    {
        if (!LoginAttemptLogic.IsStarted)
            return;

        var retryAfter = LoginAttemptLogic.GetAddressFailuresRetryAfter(UserHostAddress);
        if (retryAfter == null)
            return;

        LoginAttemptLogic.RecordDelayed(LoginAttemptType.PasskeyLogin, null, UserHostAddress, UserAgent);
        throw new ApplicationException(LoginAttemptLogic.TooManyAttemptsMessage(retryAfter.Value));
    }

    ApplicationException Failed(UserEntity? user, LoginAttemptResult result, string? explicitMessage = null)
    {
        Record(user, result);

        return new ApplicationException(explicitMessage != null && !AuthServer.AvoidExplicitErrorMessages ? explicitMessage :
            PasskeyMessage.ThePasskeyIsNotValid.NiceToString());
    }

    void Record(UserEntity? user, LoginAttemptResult result)
    {
        if (!LoginAttemptLogic.IsStarted)
            return;

        try
        {
            LoginAttemptLogic.Record(LoginAttemptType.PasskeyLogin, user?.UserName, user?.ToLite(), result, UserHostAddress, UserAgent);
        }
        catch (Exception ex)
        {
            ex.LogException();
        }
    }
}

#pragma warning disable IDE1006 // Naming Styles
public class PasskeyOptionsResponse
{
    public string optionsJson { get; set; }
    public string state { get; set; }
}

public class PasskeyRegistrationOptionsRequest
{
    public string? password { get; set; }
}

public class PasskeyStateTS
{
    public bool canHavePasskey { get; set; }
    public bool requiresPassword { get; set; }
    public string rpId { get; set; }
    public List<PasskeyTS> passkeys { get; set; }
}

public class PasskeyRegisterRequest
{
    public string credentialJson { get; set; }
    public string state { get; set; }
    public string? name { get; set; }
}

public class PasskeyLoginRequest
{
    public string credentialJson { get; set; }
    public string state { get; set; }
}

public class PasskeyTS
{
    public Lite<PasskeyEntity> passkey { get; set; }
    /// <summary>Base64Url, as the browser names the credential.</summary>
    public string credentialId { get; set; }
    public string name { get; set; }
    public DateTime creationDate { get; set; }
    public string? createdFromUserHostAddress { get; set; }
    public string? createdFromUserAgent { get; set; }
    public DateTime? lastUsed { get; set; }
    public bool isBackedUp { get; set; }
}
#pragma warning restore IDE1006 // Naming Styles
