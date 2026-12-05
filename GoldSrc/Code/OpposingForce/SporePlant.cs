using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Hide]
public sealed class SporePlant : Component, Component.ITriggerListener, Component.IDamageable
{
	private enum Growth { Growing, Ripe, Snatched, Empty }

	internal const string ModelFile = "models/spore_ammo.mdl";
	private const float GrowTime = 4;
	private const float SnatchTime = 0.66f;
	private const float RegrowTime = 10;

	[Property] public BaseAmmoResource Ammo { get; set; }
	[Sync( SyncFlags.FromHost )] private int GrowthState { get; set; }
	private Growth State
	{
		get => (Growth)GrowthState;
		set => GrowthState = (int)value;
	}
	private Growth? _shown;
	private TimeUntil _nextGrowth;
	internal bool Available => State is Growth.Growing or Growth.Ripe;

	protected override void OnStart()
	{
		if ( Networking.IsHost ) _nextGrowth = GrowTime;
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && _nextGrowth <= 0 )
		{
			switch ( State )
			{
				case Growth.Growing:
					State = Growth.Ripe;
					break;
				case Growth.Snatched:
					State = Growth.Empty;
					_nextGrowth = RegrowTime;
					break;
				case Growth.Empty:
					State = Growth.Growing;
					_nextGrowth = GrowTime;
					break;
			}
		}

		if ( State == _shown || GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		_shown = State;
		renderer.Sequence.Name = State switch
		{
			Growth.Growing => "spawndn",
			Growth.Ripe => "idle2",
			Growth.Snatched => "snatchdn",
			_ => "idle"
		};
		renderer.Sequence.Looping = State is Growth.Ripe or Growth.Empty;
		renderer.Sequence.Time = 0;
	}

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !Networking.IsHost || !Available || Ammo is null ) return;
		var controller = other.GetComponentInParent<PlayerController>();
		var inventory = controller?.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() || inventory.GiveAmmo( Ammo, 1 ) == 0 ) return;
		Snatch();
		(Sandbox.Mounting.Directory.Get( "opfor" ) as GameMount)?.NpcAudio.Emit( "weapons/spore_ammo.wav", WorldPosition );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !Available || damage.Damage <= 0 ) return;
		Snatch();
		var rotation = (WorldRotation.Angles() + new Angles( -90, Game.Random.Float( -20, 20 ), 0 )).ToRotation();
		SporeProjectile.Launch( GameObject, WorldPosition + rotation.Forward * 16, rotation.Forward, lob: true, fromPlant: true );
	}

	private void Snatch()
	{
		State = Growth.Snatched;
		_nextGrowth = SnatchTime;
	}
}
