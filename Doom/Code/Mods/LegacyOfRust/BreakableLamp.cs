namespace Doom.LegacyOfRust;

public sealed class BreakableLamp : Component, Component.IDamageable
{
	internal static readonly ThingType Type = new( 3135, "office_lamp", ThingCategory.Light, "LAMP", "AB", Radius: 12, Height: 52,
		Flags: ThingTypeFlags.Solid | ThingTypeFlags.Bright, Health: 20, Death: new( "LAMP", "CD", 5, Loop: true ) );

	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; }
	[Property] public SoundEvent BreakSound { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince BrokenSince { get; set; }
	private bool animating;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || hit.Damage <= 0 ) return;
		Health = System.Math.Max( 0, Health - hit.Damage );
		if ( Health > 0 ) return;
		BrokenSince = 0;
		if ( BreakSound is not null ) MapAudio.Play( BreakSound, WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( Health > 0 || animating ) return;
		if ( BrokenSince >= 3f / 35 && GetComponent<BoxCollider>() is { Enabled: true } box ) box.Enabled = false;
		if ( GetComponent<SpriteRenderer>() is not { } sprite ) return;
		if ( BrokenSince < 6f / 35 ) sprite.CurrentFrameIndex = 1;
		else
		{
			sprite.PlayAnimation( SpriteLoader.DeathAnimation );
			animating = true;
		}
	}
}
