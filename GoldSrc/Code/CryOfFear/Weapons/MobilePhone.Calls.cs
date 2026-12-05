namespace GoldSrc.CryOfFear;

public sealed partial class MobilePhone
{
	const float CallPoseTime = 1.1f;

	[Sync( SyncFlags.FromHost )] internal bool CallInProgress { get; private set; }

	internal bool BeginCall()
	{
		if ( !IsActive || !Owner.IsValid() || BatteryDead || CallInProgress ) return false;
		CallInProgress = true;
		CloseDialPad();
		PlayPhoneSequence( Lit ? "raise_flash" : "raise_sms", CallPoseTime );
		return true;
	}

	internal void EndCall()
	{
		if ( !CallInProgress ) return;
		CallInProgress = false;
		if ( IsActive ) PlayPhoneSequence( Lit ? "lower_flash" : "lower_sms", CallPoseTime );
	}
}
