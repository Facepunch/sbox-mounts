namespace Source1.Hl2;

public sealed class VortigauntNpc : CreatureNpc
{
	private protected override void FireTraceShot( SceneTraceResult hit, float damage )
	{
		var antlion = hit.GameObject?.GetComponentInParent<AntlionNpc>();
		bool dispels = antlion.IsValid();
		bool worker = antlion is AntlionWorkerNpc;
		base.FireTraceShot( hit, dispels && !worker ? damage * 4 : damage );

		if ( !dispels ) return;
		if ( worker && antlion.IsValid() && antlion.Health > 0 ) antlion.FlipFromZap( false );
		DispelAroundZap( hit.HitPosition );
	}

	void DispelAroundZap( Vector3 origin )
	{
		const float radius = 200;
		var bounds = BBox.FromPositionAndSize( origin, Vector3.One * (2 * radius) );
		foreach ( var antlion in Scene.GetAllComponents<AntlionNpc>() )
		{
			if ( antlion is AntlionWorkerNpc || antlion.Health <= 0 ) continue;
			var body = CombatNpc.Body( antlion.GameObject );
			if ( !bounds.Overlaps( body ) || Scene.Trace.Ray( origin, body.Center ).WithTag( "world" ).WithoutTags( "trigger" ).Run().Hit ) continue;

			var offset = (antlion.WorldPosition - origin).WithZ( 0 );
			var falloff = MathX.Lerp( 1f, 0.1f, offset.Length / (radius * 0.75f) );
			antlion.FlipFromZap( true );
			Npcs.Knockback( antlion.GameObject, (offset.Normal * 1.5f + Vector3.Up * 0.5f) * (radius * falloff) );
		}
	}
}

/// <summary>Raises its arms before fighting and holds the alert stance between zaps.</summary>
[Title( "Vortigaunt Combat Stance" )]
public sealed class Vortigaunt : CreatureBehaviour
{
	enum Stance { Relaxed, Raising, Ready, Lowering }

	[Sync( SyncFlags.FromHost )] Stance State { get; set; }
	string _raise, _lower, _ready;
	TimeUntil _transition, _relax;
	// Readiness decays from 1 to the relaxed threshold of 0.1 over a 30-second scale.
	readonly float _relaxDelay = (1f - 0.1f) * 30f / Game.Random.Float( 0.7f, 1.3f );

	SoundHandle _powerup, _voiceLoop;
	AnimationPlayer _player;
	string _soundClip;

	internal void PlayVoiceEvent( AnimationPlayer player, string marker )
	{
		switch ( marker )
		{
			case "AE_VORTIGAUNT_ZAP_POWERUP":
				PlayLoop( ref _powerup, "NPC_Vortigaunt.ZapPowerup" );
				break;
			case "AE_VORTIGAUNT_SHOOT_SOUNDSTART":
				PlayLoop( ref _voiceLoop, "NPC_Vortigaunt.StartShootLoop" );
				break;
			case "AE_VORTIGAUNT_HEAL_STARTSOUND":
				PlayLoop( ref _voiceLoop, "NPC_Vortigaunt.StartHealLoop" );
				break;
			case "AE_VORTIGAUNT_ZAP_SHOOT":
			case "AE_VORTIGAUNT_ZAP_DONE":
				StopLoops();
				return;
			default:
				return;
		}
		_player = player;
		_soundClip = player.Current;
	}

	void PlayLoop( ref SoundHandle handle, string name )
	{
		handle?.Stop();
		if ( Sounds.Sound( name, MountContent.Of( GameObject ) ) is not { } sound ) return;
		handle = GameObject.PlaySound( sound );
		if ( handle is not null ) handle.Pitch = 1.5f;
	}

	protected override void OnUpdate()
	{
		if ( _player is not null && (_player.Current != _soundClip || _player.Finished || Npc is not { Health: > 0 }) )
			StopLoops();
	}

	protected override void OnDisabled() => StopLoops();

	void StopLoops()
	{
		_powerup?.Stop();
		_voiceLoop?.Stop();
		_powerup = _voiceLoop = null;
		_player = null;
		_soundClip = null;
	}

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_raise = sequences.FindActivity( "ACT_VORTIGAUNT_TO_ACTION" );
		_lower = sequences.FindActivity( "ACT_VORTIGAUNT_TO_IDLE" );
		_ready = sequences.FindActivity( "ACT_IDLE_STIMULATED" ) ?? sequences.FindActivity( "ACT_IDLE_ANGRY" );
	}

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices => [(_raise, false), (_lower, false), (_ready, true)];
	public override string Animation => State == Stance.Raising ? _raise : State == Stance.Lowering ? _lower : null;
	public override string TranslateActivity( string activity ) => State == Stance.Ready && activity == "ACT_IDLE" ? _ready : null;

	public override bool Think( GameObject target )
	{
		if ( target.IsValid() )
			_relax = _relaxDelay;

		if ( State is Stance.Raising or Stance.Lowering )
		{
			if ( !_transition ) return true;
			State = State == Stance.Raising ? Stance.Ready : Stance.Relaxed;
		}

		if ( State == Stance.Relaxed && target.IsValid() )
			State = Stance.Raising;
		else if ( State == Stance.Ready && _relax )
			State = Stance.Lowering;
		else
			return false;

		Npc.Movement?.Stop();
		_transition = Duration( Animation, 0 );
		return true;
	}
}
