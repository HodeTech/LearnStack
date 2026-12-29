namespace LearnStack.SharedKernel.Email;

/// <summary>An absent status cannot imply a queued delivery.</summary>
public enum InvitationEmailDeliveryStatus { Unavailable, Queued, SubmissionAccepted, Failed, Unresolved }
