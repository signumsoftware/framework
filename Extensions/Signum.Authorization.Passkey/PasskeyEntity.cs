using System.ComponentModel;

namespace Signum.Authorization.Passkey;

/// <summary>A WebAuthn / FIDO2 discoverable credential of a user. Only the public key is stored.</summary>
[EntityKind(EntityKind.System, EntityData.Transactional)]
public class PasskeyEntity : Entity
{
    public Lite<UserEntity> User { get; set; }

    [StringLengthValidator(Max = 100)]
    public string Name { get; set; }

    [UniqueIndex]
    [DbType(Size = 1023), QueryableProperty(false)]
    public byte[] CredentialId { get; set; }

    [DbType(Size = 2048), QueryableProperty(false)]
    public byte[] PublicKey { get; set; }

    public long SignCount { get; set; }

    /// <summary>
    /// The model of the authenticator or the passkey provider (Windows Hello, a YubiKey 5, Google Password Manager, 1Password...), or
    /// <see cref="Guid.Empty"/> if it does not tell. Without attestation (the default) it is only what the authenticator says about itself.
    /// </summary>
    public Guid AaGuid { get; set; }

    /// <summary>How the browser can reach the authenticator, separated by commas: internal, usb, nfc, ble, hybrid (a phone, scanning a QR code)...</summary>
    [StringLengthValidator(Max = 100)]
    public string? Transports { get; set; }

    /// <summary>
    /// The passkey can be copied to other devices (a synced or multi-device passkey), instead of living in one piece of hardware.
    /// Decided when the passkey is created and never changes: the best way to tell a password manager from a device-bound passkey.
    /// <list type="bullet">
    /// <item>true: Google Password Manager, iCloud Keychain (Touch ID / Face ID in Apple devices), 1Password, Bitwarden, Dashlane,
    /// Samsung Pass, Microsoft Password Manager.</item>
    /// <item>false: security keys (YubiKey, Feitian, Titan), Windows Hello keeping the passkey in the TPM of the computer, smart cards.</item>
    /// </list>
    /// </summary>
    public bool IsBackupEligible { get; set; }

    /// <summary>
    /// The passkey is right now copied outside the device where it was created. Only possible if <see cref="IsBackupEligible"/>,
    /// and it can change, so it is updated on every login.
    /// <list type="bullet">
    /// <item>true: a passkey in Google Password Manager already synced to the Google account, or in iCloud Keychain with the keychain turned on.</item>
    /// <item>false: a YubiKey (never), or a passkey just created in a phone that has not synced yet or with the synchronization turned off.</item>
    /// </list>
    /// In the passkeys page it tells the user that losing the device does not lose the passkey.
    /// </summary>
    public bool IsBackedUp { get; set; }

    public DateTime CreationDate { get; set; }

    /// <summary>The address the passkey was created from: to recognise a passkey that the user did not create.</summary>
    [StringLengthValidator(Max = 100)]
    public string? CreatedFromUserHostAddress { get; set; }

    [StringLengthValidator(Max = 300)]
    public string? CreatedFromUserAgent { get; set; }

    public DateTime? LastUsed { get; set; }

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

[AutoInit]
public static class PasskeyOperation
{
    public static DeleteSymbol<PasskeyEntity> Delete;
}

[AllowUnauthenticated]
public enum PasskeyMessage
{
    [Description("Sign in with a passkey")]
    SignInWithAPasskey,
    Passkeys,
    Passkey,
    [Description("Created")]
    Created,
    [Description("Last used")]
    LastUsed,
    [Description("Add a passkey")]
    AddAPasskey,
    [Description("Passkeys let you sign in with your fingerprint, face, screen lock or a security key, instead of a password.")]
    PasskeysLetYouSignInWithYourFingerprintFaceScreenLockOrASecurityKey,
    [Description("You have no passkeys yet")]
    YouHaveNoPasskeysYet,
    [Description("Name of the passkey")]
    NameOfThePasskey,
    [Description("Passkey of {0}")]
    PasskeyOf0,
    [Description("The passkey '{0}' has been added")]
    ThePasskey0HasBeenAdded,
    [Description("Do you want to remove the passkey '{0}'? You will not be able to sign in with it anymore.")]
    DoYouWantToRemoveThePasskey0,
    [Description("Never used")]
    NeverUsed,
    [Description("The passkey is not valid")]
    ThePasskeyIsNotValid,
    [Description("This passkey is no longer registered here. Remove it from your device or password manager.")]
    ThisPasskeyIsNoLongerRegisteredHereRemoveItFromYourDeviceOrPasswordManager,
    [Description("The passkey request has expired, please try again")]
    ThePasskeyRequestHasExpiredPleaseTryAgain,
    [Description("The user {0} can not use passkeys")]
    TheUser0CanNotUsePasskeys,
    [Description("You can not have more than {0} passkeys")]
    YouCanNotHaveMoreThan0Passkeys,
    [Description("This device already has a passkey for your user")]
    ThisDeviceAlreadyHasAPasskeyForYourUser,
    [Description("Passkeys are not supported by this browser")]
    PasskeysAreNotSupportedByThisBrowser,
    [Description("Add a passkey for {0}")]
    AddAPasskeyFor0,
    [Description("Enter the current password of {0} to add a passkey")]
    EnterTheCurrentPasswordOf0ToAddAPasskey,
    [Description("Sign in faster next time")]
    SignInFasterNextTime,
    [Description("Do you want to add a passkey to this device? Next time you will be able to sign in with your fingerprint, face or screen lock instead of your password.")]
    DoYouWantToAddAPasskeyToThisDevice,
    [Description("Not now")]
    NotNow,
    [Description("Do not ask again on this device")]
    DoNotAskAgainOnThisDevice,
    [Description("It can be synced to other devices, like in a password manager. Otherwise it lives in one device or security key.")]
    ItCanBeSyncedToOtherDevicesLikeInAPasswordManager,
    [Description("A copy exists right now outside the device where it was created")]
    ACopyExistsRightNowOutsideTheDeviceWhereItWasCreated,
}
