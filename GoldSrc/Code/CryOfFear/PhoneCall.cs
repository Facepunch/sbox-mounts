using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class PhoneCall : MapEntity
{
	const float AnswerDelay = 3;
	const float EndDelay = 1;
	const string ConnectTone = "phone/tone_send.wav";

	enum Phase { Idle, Ringing, Connecting, Speaking }

	public record struct Caption( int Number, float Delay );
	[Property] public string Sample { get; set; }
	[Property] public bool MandatoryRing { get; set; }
	[Property] public Caption[] Captions { get; set; } = [];

	Phase _phase;
	PlayerController _recipient;
	MobilePhone _phone;
	TimeUntil _next;
	int _caption;
	SoundHandle _sound;

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost || _phase != Phase.Idle ) return;

		var player = activator?.GetComponentInParent<PlayerController>();
		var phone = player?.GetComponentInChildren<BaseInventoryComponent>()?.Items.OfType<MobilePhone>().FirstOrDefault();
		if ( !phone.IsValid() || phone.BatteryDead || MapState.PlayerVitals( player ) is not { Health: > 0 } ) return;

		_recipient = player;
		_phone = phone;
		_phase = Phase.Ringing;
		PlaySound( MandatoryRing ? "phone/phone_ringing.wav" : "phone/phone_ringtone.wav", player.EyePosition );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || _phase == Phase.Idle ) return;

		if ( !_phone.IsValid() || !_recipient.IsValid() || _phone.Owner != _recipient || _phone.BatteryDead ||
			MapState.PlayerVitals( _recipient ) is not { Health: > 0 } )
		{
			ResetCall();
			return;
		}

		switch ( _phase )
		{
			case Phase.Ringing when _phone.IsActive && !_phone.CallInProgress:
				_phase = Phase.Connecting;
				_next = AnswerDelay;
				break;
			case Phase.Connecting when !_phone.IsActive || _phone.CallInProgress:
				_phase = Phase.Ringing;
				break;
			case Phase.Connecting when _next <= 0:
				StartDialogue();
				break;
			case Phase.Speaking when !_phone.IsActive:
				ResetCall();
				break;
			case Phase.Speaking when _next <= 0:
				AdvanceDialogue();
				break;
		}
	}

	void StartDialogue()
	{
		if ( !_phone.BeginCall() ) return;

		if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
			mount.NpcAudio.Emit( ConnectTone, _recipient.EyePosition );
		PlaySound( Sample, _recipient.EyePosition );
		_phase = Phase.Speaking;
		_caption = 0;
		_next = Captions.Length == 0 ? EndDelay : Captions[0].Delay;
	}

	void AdvanceDialogue()
	{
		if ( _caption >= Captions.Length )
		{
			var activator = _recipient.GameObject;
			var position = _recipient.EyePosition;
			ResetCall();
			if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
				mount.NpcAudio.Emit( ConnectTone, position );
			Fire( OnTrigger, activator );
			return;
		}

		var caption = Captions[_caption++];
		var duration = _caption < Captions.Length ? Captions[_caption].Delay : EndDelay;
		_next = duration;
		if ( caption.Number > 0 ) ShowCaption( caption.Number, duration );
	}

	void ResetCall()
	{
		if ( _phase == Phase.Speaking && _phone.IsValid() ) _phone.EndCall();
		_phase = Phase.Idle;
		_phone = null;
		_recipient = null;
		StopSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( string sample, Vector3 position )
	{
		_sound?.Stop();
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
			_sound = NpcAudio.Play( mount.NpcAudio.Find( sample ), position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void StopSound()
	{
		_sound?.Stop();
		_sound = null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowCaption( int number, float duration )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "cof" ) is not CryOfFearMount mount ) return;

		Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
		{
			Text = mount.GetSubtitle( number ),
			Position = new Vector2( -1, 0.82f ),
			Color = Color.White,
			HoldTime = duration
		} );
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost && _phase == Phase.Speaking && _phone.IsValid() ) _phone.EndCall();
		_phase = Phase.Idle;
		_phone = null;
		_recipient = null;
		_sound?.Stop();
		_sound = null;
	}
}
