namespace LearnStack.SharedKernel.Jobs;

/// <summary>Source and independent root shared by the job producer and the process-wide span listener.</summary>
public static class BackgroundJobTraceNames
{
    public const string Source = "learnstack.jobs";
    public const string RecipientSubmission = "job.recipient_submission";
}
