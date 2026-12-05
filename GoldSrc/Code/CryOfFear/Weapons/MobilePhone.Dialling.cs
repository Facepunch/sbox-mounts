using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

public sealed partial class MobilePhone
{
	PhoneDialPad _dialPad;
	TimeUntil _canDialAgain;

	IEnumerable<PhoneDialCheck> NearbyDialChecks() =>
		Scene.GetAllComponents<PhoneDialCheck>().Where( check => check.InRange( Owner ) );

	internal string DialNote => NearbyDialChecks().Select( check => BasementCode.ReadNote( check.Map ) )
		.FirstOrDefault( note => !string.IsNullOrEmpty( note ) );

	bool CanOpenDialPad() => !IsProxy && !Application.IsDedicatedServer && !_dialPad.IsValid() && !BatteryDead &&
		!CallInProgress && IsActive && Owner.IsValid() && NearbyDialChecks().Any() && !Scene.GetAllComponents<NumberPad>().Any();

	void OpenDialPad()
	{
		var go = new GameObject( false, "Mobile phone dial pad" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved;
		go.AddComponent<ScreenPanel>().ZIndex = 200;
		_dialPad = go.AddComponent<PhoneDialPad>();
		_dialPad.Phone = this;
		go.Enabled = true;
	}

	internal void CloseDialPad()
	{
		if ( _dialPad.IsValid() ) _dialPad.GameObject.Destroy();
		_dialPad = null;
	}

	internal void PlayDialDigit( char digit )
	{
		if ( ContentMount is not CryOfFearMount mount || !Owner.IsValid() ) return;
		var name = digit switch
		{
			'0' => "zero", '1' => "one", '2' => "two", '3' => "three", '4' => "four",
			'5' => "five", '6' => "six", '7' => "seven", '8' => "eight", '9' => "nine",
			_ => null
		};
		if ( name is not null )
			NpcAudio.Play( mount.NpcAudio.Find( $"phone/tone_{name}.wav" ), Owner.EyePosition, attenuation: 0 );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	internal void SubmitDial( string number )
	{
		if ( !IsActive || !Owner.IsValid() || BatteryDead || CallInProgress || _canDialAgain > 0 ||
			MapState.PlayerVitals( Owner ) is not { Health: > 0 } || string.IsNullOrEmpty( number ) ||
			number.Length > PhoneDialPad.MaxDigits || !number.All( char.IsAsciiDigit ) )
			return;

		_canDialAgain = 0.5f;
		var match = NearbyDialChecks().FirstOrDefault( check => check.Number == number );
		ContentMount?.NpcAudio.Emit( "phone/tone_send.wav", Owner.EyePosition );
		if ( match.IsValid() ) match.Dial( Owner );
		DialResult( match.IsValid() );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void DialResult( bool connected )
	{
		if ( !IsProxy && _dialPad.IsValid() )
		{
			if ( connected ) CloseDialPad();
			else _dialPad.ShowResult( "No answer" );
		}
	}
}
