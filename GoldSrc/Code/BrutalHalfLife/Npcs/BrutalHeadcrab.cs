using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Headcrab" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_headcrab", "headcrab", MonsterClass.AlienPrey, 10, 12, 24, 58.16f, Mount = "bhl",
	Attack = NpcAttack.Leap, Damage = 10, Range = 256, Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed class BrutalHeadcrab : Headcrab
{
	const int GlitchFlag = 2048;
	const int MainBodyBase = 144;
	int _biteAction = -1;
	bool _fastGait;

	[Property, Sync( SyncFlags.FromHost ), Change( nameof( GlitchChanged ) )]
	public bool Glitched { get; set; }

	internal override float LeapCooldown => 2;
	internal override IEnumerable<StudioSequence> ExtraSequences =>
		base.ExtraSequences.Concat( Activities( Ranged ) ).Append( Find( "walk_g" ) ).Append( Find( "run_g" ) );

	internal override int EffectiveBody
	{
		get
		{
			var body = System.Math.Max( 0, base.EffectiveBody );
			return Glitched ? body - body / MainBodyBase % 3 * MainBodyBase + MainBodyBase * 2 : body;
		}
	}

	internal void ApplyMapSpawn( Bsp.Entity entity, string mapName )
	{
		Glitched = (entity.SpawnFlags & GlitchFlag) != 0 ||
			(mapName == "_zoo" && Game.Random.Int( 0, 100 ) < 10);
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost )
		{
			var date = System.DateTime.Now;
			var halloween = date is { Month: 10, Day: 31 } or { Month: 11, Day: 1 };
			Glitched |= halloween && Game.Random.Int( 0, 100 ) < 60;
			if ( Glitched ) Health = MaxHealth = Game.Random.Int( 40, 50 );
		}
		base.OnStart();
	}

	internal override void OnModelLoaded( ModelLoader loader )
	{
		base.OnModelLoaded( loader );
		EyeHeight = 20;
		// The mounted variant applies its stronger bite on the inherited leap's contact.
		if ( GetComponent<HeadcrabBite>() is { } bite ) bite.Enabled = false;
		if ( Networking.IsHost ) GameObject.GetOrAddComponent<BrutalHeadcrabBite>().Crab = this;
	}

	void GlitchChanged( bool previous, bool current )
	{
		if ( Renderer.IsValid() && Renderer.Model.IsValid() ) ApplyAppearance( Renderer.Model );
	}

	internal override bool Pursue( Vector3 goal )
	{
		if ( !Glitched ) return base.Pursue( goal );
		if ( Movement?.MoveTarget.HasValue != true ) _fastGait = Game.Random.Int( 0, 100 ) < 50;
		var sequence = Find( _fastGait ? "run_g" : "walk_g" );
		var speed = sequence?.GroundSpeed ?? Definition.Speed;
		return MoveToward( goal, 128, speed / Definition.Speed );
	}

	internal override StudioSequence MovementSequence( float speed ) =>
		Glitched && speed > 12 ? Find( speed > Definition.Speed ? "run_g" : "walk_g" ) : base.MovementSequence( speed );

	internal override void HandleActionEvent( int id )
	{
		base.HandleActionEvent( id );
		if ( id == 2 && Find( Action )?.Description.Activity == Ranged ) _biteAction = ActionSerial;
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		if ( GetComponent<ScriptedActor>()?.PlayingDeath == true ) hit.Cancelled = true;
		else base.ModifyDamage( hit );
	}

	internal void Bite( Collision collision )
	{
		if ( !Networking.IsHost || _biteAction != ActionSerial || IsOnGround || PhysicsCarrier.IsValid() ||
			Find( Action ) is not { } jump || ActionTime >= jump.Duration ) return;
		var other = collision.Other.GameObject;
		if ( other?.GetComponentInParent<IDamageable>() is not Component victim || ClassOf( victim.GameObject ) == Classification ) return;

		_biteAction = -1;
		var damage = new DamageInfo( Definition.Damage * (Glitched ? 1.5f : 1f), GameObject, GameObject )
		{
			Origin = WorldPosition,
			Position = collision.Contact.Point
		};
		damage.Tags.Add( "slash" );
		EmitSound( Sounds.Hit, WorldPosition, VoiceVolume, VoicePitch, attenuation: GoldSrcSoundEvents.Idle );
		((IDamageable)victim).OnDamage( damage );
		if ( victim.GameObject.GetComponent<PlayerController>() is { } player )
		{
			var roll = Glitched ? 5.25f : 3.25f;
			PunchPlayer( player, Vector3.Zero, new Angles( Glitched ? -10 : -6.25f, 0, Game.Random.Float( -roll, roll ) ) );
		}
	}
}

[Hide]
public sealed class BrutalHeadcrabBite : Component, Component.ICollisionListener
{
	internal BrutalHeadcrab Crab { get; set; }
	void ICollisionListener.OnCollisionStart( Collision collision ) => Crab?.Bite( collision );
}
