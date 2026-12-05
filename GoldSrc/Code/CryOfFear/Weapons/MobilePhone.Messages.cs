using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

public sealed partial class MobilePhone
{
	const int PoweredOffScreen = 7;
	const int LowBatteryScreen = 8;
	const float MessageAnimationTime = 1.52f;

	[Property, Hide, Sync( SyncFlags.FromHost )] public int MessageScreen { get; set; }
	[Property, Hide] public bool MessagePending { get; set; }
	[Property, Hide] public bool LowBattery { get; set; }

	int _appliedScreen = -1;
	TimeUntil _showMessageAt;
	TimeUntil _nextBatteryWarning;
	int VisibleScreen => BatteryDead ? PoweredOffScreen : MessageScreen;

	void ApplyScreen()
	{
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		_appliedScreen = VisibleScreen;
		renderer.SetBodyGroup( "nerds", _appliedScreen );
		renderer.SetBodyGroup( "screen", BatteryDead ? 1 : 0 );
	}

	internal void ReceiveMessage( int screen, bool silent, bool lowBattery )
	{
		if ( !Owner.IsValid() || screen is < 0 or > LowBatteryScreen ) return;

		if ( !silent )
		{
			ContentMount?.NpcAudio.Emit( "weapons/mobile/mobile_sms.wav", Owner.EyePosition, attenuation: 0.8f );
			ContentMount?.NpcAudio.Emit( "phone/phone_vibrate.wav", Owner.EyePosition, attenuation: 0.8f );
		}
		if ( BatteryDead ) return;

		MessageScreen = screen;
		MessagePending = true;
		if ( lowBattery )
		{
			LowBattery = true;
			_nextBatteryWarning = 0;
		}
		if ( !IsActive || CallInProgress ) return;

		_showMessageAt = MessageAnimationTime;
		PlayPhoneSequence( Lit ? "flash_looksms" : "sms_looksms", MessageAnimationTime );
	}

	void ShowPendingMessage()
	{
		if ( !IsActive || !Owner.IsValid() || BatteryDead || CallInProgress || _showMessageAt > 0 ) return;
		MessagePending = false;
		ShowMessage( MessageScreen );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowMessage( int screen )
	{
		if ( Application.IsDedicatedServer || ContentMount is not CryOfFearMount mount ) return;
		var message = mount.GetPhoneMessage( screen );
		Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
		{
			Text = message,
			Position = new Vector2( -1, 0.82f ),
			Color = Color.White,
			HoldTime = 4,
			FadeOut = 0.3f
		} );
	}

	internal void UpdateLowBatteryWarning()
	{
		if ( !LowBattery || BatteryDead || _nextBatteryWarning > 0 || !Owner.IsValid() ) return;

		_nextBatteryWarning = 10;
		var volume = IsActive ? 1 : 0.25f;
		ContentMount?.NpcAudio.Emit( "weapons/mobile/low_battery_warn.wav", Owner.EyePosition, volume, attenuation: 0 );
		ContentMount?.NpcAudio.Emit( "phone/phone_vibrate.wav", Owner.EyePosition, volume, attenuation: 0 );
	}
}
