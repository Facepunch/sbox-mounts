using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Vortigaunt" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_alien_slave", "islave", MonsterClass.AlienMilitary, 30, 16, 72, 140,
	Mount = "bhl", Attack = NpcAttack.Shock, Damage = 10, Range = 784, Aliases = ["monster_vortigaunt"], Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed partial class BrutalVortigaunt : Vortigaunt, INonSolidBlastTarget
{
	bool INonSolidBlastTarget.IsWithinBlastRadius( Vector3 origin, float radius ) =>
		PhasedOut && HullCenter.DistanceSquared( origin ) <= radius * radius;

	const int OpenHead = 0;
	const int HalfClosedHead = 8;
	const int ClosedHead = 9;
	const float EyelidTransition = 0.02f;

	enum BlinkPhase { Open, Closing, Closed, Opening }

	BlinkPhase _blink;
	TimeUntil _nextBlink;
	TimeUntil _eyelidDelay;
	bool _dazzled;

	[Sync( SyncFlags.FromHost ), Change( nameof( BlinkHeadChanged ) )]
	int BlinkHead { get; set; }

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		WaitUntilProvoked = (entity.SpawnFlags & 64) != 0;
		AlertGroup = entity.GetString( "netname" );
		TeleportSprite = entity.GetString( "message" );
	}

	internal override void OnModelLoaded( ModelLoader loader )
	{
		base.OnModelLoaded( loader );
		if ( Networking.IsHost ) _nextBlink = Game.Random.Float( 2, 9 );
	}

	internal override void ApplyEquipment()
	{
		base.ApplyEquipment();
		BlinkHeadChanged( BlinkHead, BlinkHead );
		if ( PhasedOut ) ApplyPhaseAppearance( true );
	}

	void BlinkHeadChanged( int before, int after )
	{
		if ( Renderer.IsValid() && Renderer.Model.IsValid() && CanBlink )
			Renderer.SetBodyGroup( "head", after );
	}

	bool CanBlink => Renderer.GetBodyGroup( "head" ) is OpenHead or HalfClosedHead or ClosedHead;

	internal void Dazzle()
	{
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() || !CanBlink || _dazzled || Health <= 0 ) return;

		_dazzled = true;
		InterruptAction();
		Animation.ClearLookTarget();
	}

	internal override GameObject FindVisibleEnemy() => _dazzled ? null : base.FindVisibleEnemy();

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && Health > 0 && Renderer?.Animation.IsValid == true )
		{
			if ( CanBlink ) UpdateBlink();
			else _dazzled = false;
		}

		base.OnUpdate();
	}

	void UpdateBlink()
	{
		switch ( _blink )
		{
			case BlinkPhase.Open when _dazzled || _nextBlink <= 0:
				BlinkHead = HalfClosedHead;
				_eyelidDelay = EyelidTransition;
				_nextBlink = Game.Random.Float( 2, 9 );
				_blink = BlinkPhase.Closing;
				break;
			case BlinkPhase.Closing when _eyelidDelay <= 0:
				BlinkHead = ClosedHead;
				_eyelidDelay = _dazzled ? Game.Random.Float( 0.9f, 2.6f ) : Game.Random.Float( 0.05f, 0.08f );
				_blink = BlinkPhase.Closed;
				break;
			case BlinkPhase.Closed when _eyelidDelay <= 0:
				BlinkHead = HalfClosedHead;
				_eyelidDelay = EyelidTransition;
				_blink = BlinkPhase.Opening;
				break;
			case BlinkPhase.Opening when _eyelidDelay <= 0:
				BlinkHead = OpenHead;
				_dazzled = false;
				_blink = BlinkPhase.Open;
				break;
		}
	}
}
