namespace Signum.Mailing;

public abstract class EmailSenderBase
{

    EmailSenderConfigurationEntity senderConfig;
    protected EmailSenderBase(EmailSenderConfigurationEntity senderConfig)

    {
        this.senderConfig = senderConfig;
    }

    /// <summary>
    /// Sending a mail is a side effect of what the user does, not something done to EmailMessageEntity:
    /// it does not need the user to have access to the type.
    /// </summary>
    public virtual void Send(EmailMessageEntity email)
    {
        using (ExecutionMode.Global())
        using (OperationLogic.AllowSave<EmailMessageEntity>())
        {
            if (!EmailLogic.Configuration.SendEmails)
            {
                email.State = EmailMessageState.Sent;
                email.Sent = Clock.Now;
                email.Save();
                return;
            }

            try
            {
                SendInternal(email);

                email.State = EmailMessageState.Sent;
                email.Sent = Clock.Now;
                email.SentBy = senderConfig.ToLite();
                email.Save();
            }
            catch (Exception ex)
            {
                if (Transaction.InTestTransaction) //Transaction.IsTestTransaction
                    throw;
                var exLog = ex.LogException().ToLite();

                try
                {
                    using (var tr = Transaction.ForceNew())
                    {
                        email.Exception = exLog;
                        email.State = EmailMessageState.SentException;
                        email.Save();

                        tr.Commit();
                    }
                }
                catch { } //error updating state for email  

                throw;
            }
        }
    }

    protected abstract void SendInternal(EmailMessageEntity email);
}
