using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CrackLifeAnniversary;

[Title( "Phone" ), Category( "Crack-Life: Anniversary" )]
[WeaponPickup( "phone", null, 0, WeaponBucket.Equipment, 2, SelectionBucket = 0, Weight = 0, Mount = "clanniversary" )]
public sealed class Phone : StudioWeapon
{
	enum Conversation { Idle, Ringing, Request, Reply, Scripted, Cooldown }

	[Sync( SyncFlags.FromHost )] bool Talking { get; set; }
	PhoneSupport Service { get; set; }
	Conversation _conversation;
	TimeUntil _nextStage, _nextSelection;
	ScriptedPhoneCall _scriptedCall;
	int _nextLine, _endLine;

	internal override string WorldModelPath => "models/p_crowbar.mdl";
	internal override bool CanIdle => !Talking;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Item;
		UsesAmmo = UsesClips = false;
		PrimaryAutomatic = SecondaryAutomatic = false;
		PrimaryDelay = SecondaryDelay = 1;
	}

	public override bool CanPrimaryAttack() => !Talking && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !Talking && base.CanSecondaryAttack();
	protected override bool OnHolstering( BaseInventoryItem next ) => !Talking && base.OnHolstering( next );
	public override void PrimaryAttack() => BeginCall();
	public override void SecondaryAttack() => CycleService();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void CycleService()
	{
		if ( !IsActive || !Owner.IsValid() || Talking || _nextSelection > 0 ) return;
		_nextSelection = 1;
		Service = Service == PhoneSupport.Airstrike ? PhoneSupport.Ammo : Service + 1;
		var name = Service == PhoneSupport.Health ? "Health Kit" : Service.ToString();
		using ( Rpc.FilterInclude( Owner.Network.Owner ?? Connection.Local ) ) ShowMessage( $"CALL REQUEST: {name}" );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginCall()
	{
		if ( !IsActive || !Owner.IsValid() || _conversation != Conversation.Idle ||
			ContentMount is not { } mount ) return;

		var scripted = Owner.GetComponent<IncomingPhoneCall>()?.Take();
		if ( scripted.IsValid() )
		{
			_scriptedCall = scripted;
			_nextLine = System.Math.Clamp( scripted.FirstLine, 0, ScriptedPhoneCall.LineDelays.Length );
			_endLine = _nextLine + System.Math.Clamp( scripted.LineCount, 0, ScriptedPhoneCall.LineDelays.Length - _nextLine );
			Talking = true;
			_conversation = Conversation.Scripted;
			_nextStage = 2;
			PlayCallAnimation( "make_call" );
			scripted.Answer( Owner.GameObject );
			return;
		}

		var hit = TraceLineOfFire( Owner.EyeTransform.ForwardRay, 8192, 0 ).WithoutTags( "trigger" ).Run();
		if ( !hit.Hit || hit.StartedSolid ) return;
		if ( WaterBody.Find( Scene, hit.EndPosition ).IsValid() )
		{
			using ( Rpc.FilterInclude( Owner.Network.Owner ?? Connection.Local ) )
				ShowMessage( "Coordinates cannot be marked underwater." );
			return;
		}

		Talking = true;
		_conversation = Conversation.Ringing;
		_nextStage = 3.5f;
		PhoneDelivery.Schedule( Owner.GameObject, hit.EndPosition + hit.Normal, Service );
		mount.NpcAudio.Emit( "weapons/phonecall.wav", Owner.WorldPosition );
		PlayCallAnimation( "make_call" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || _conversation == Conversation.Idle || _nextStage > 0 ) return;
		if ( !Owner.IsValid() )
		{
			Talking = false;
			_conversation = Conversation.Idle;
			_scriptedCall = null;
			return;
		}

		switch ( _conversation )
		{
			case Conversation.Ringing:
				PlayCallAnimation( "talk" );
				_nextStage = PlayVoice( false );
				_conversation = Conversation.Request;
				break;
			case Conversation.Request:
				_nextStage = PlayVoice( true );
				_conversation = Conversation.Reply;
				break;
			case Conversation.Reply:
				EndCall( 5 );
				break;
			case Conversation.Scripted:
				PlayScriptedLine();
				break;
			case Conversation.Cooldown:
				_conversation = Conversation.Idle;
				break;
		}
	}

	void PlayScriptedLine()
	{
		if ( !_scriptedCall.IsValid() || _nextLine >= _endLine )
		{
			_scriptedCall = null;
			EndCall( 2 );
			return;
		}

		var line = _nextLine++;
		ContentMount?.NpcAudio.Emit( $"newsounds/bog_phone{line + 1}.wav", Owner.WorldPosition );
		_scriptedCall.ShowTitle( Owner, line );
		_nextStage = ScriptedPhoneCall.LineDelays[line];
	}

	void EndCall( float cooldown )
	{
		PlayCallAnimation( "stoptalk" );
		Talking = false;
		_nextStage = cooldown;
		_conversation = Conversation.Cooldown;
	}

	float PlayVoice( bool answering )
	{
		var service = Service.ToString().ToLowerInvariant();
		var variant = Game.Random.Int( 1, 3 );
		var prefix = answering ? "phone_bog" : "phone";
		ContentMount?.NpcAudio.Emit( $"weapons/{prefix}_{service}{variant}.wav", Owner.WorldPosition );
		if ( !answering ) return Service == PhoneSupport.Health && variant > 1 ? 3 : 2;
		return Service switch
		{
			PhoneSupport.Airstrike => variant == 2 ? 4 : 4.5f,
			PhoneSupport.Ammo when variant == 3 => 3,
			_ => 3.5f
		};
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayCallAnimation( string sequence ) => ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, holdLastFrame: sequence == "make_call" );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowMessage( string text ) => Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
	{
		Text = text, Position = new Vector2( -1, 0.65f ), Color = Color.White, HoldTime = 1.5f
	} );
}
