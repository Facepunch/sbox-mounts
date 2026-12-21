namespace Doom;

public sealed class CommanderKeen : Component, Component.IDamageable
{
	internal const int DoorTag = 666;
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; } = 100;
	[Property] public SoundEvent DeathSound { get; set; }
	[Property] public SoundEvent PainSound { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnDeath ) )] private bool Dead { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil PainUntil { get; set; }
	private bool painSoundPending;
	private TimeSince? dying;
	private bool screamed;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Dead || damage.Damage <= 0 ) return;
		Health = System.Math.Max( 0, Health - damage.Damage );
		if ( Health > 0 )
		{
			PainUntil = 12f / 35;
			painSoundPending = true;
			return;
		}
		Dead = true;
	}

	private void OnDeath( bool previous, bool dead )
	{
		if ( !dead ) return;
		if ( GetComponent<SpriteRenderer>() is { } renderer ) renderer.PlayAnimation( SpriteLoader.DeathAnimation );
		dying = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Dead )
		{
			if ( !Application.IsHeadless && GetComponent<SpriteRenderer>() is { } sprite )
				sprite.CurrentFrameIndex = PainUntil > 0 ? 1 : 0;
			if ( painSoundPending && PainUntil <= 8f / 35 )
			{
				painSoundPending = false;
				MapAudio.Play( PainSound, WorldPosition );
			}
			return;
		}
		if ( dying is not { } elapsed ) return;
		if ( Networking.IsHost && !screamed && elapsed >= 12f / 35 )
		{
			screamed = true;
			if ( DeathSound is not null ) MapAudio.Play( DeathSound, WorldPosition );
		}
		if ( elapsed < 60f / 35 ) return;
		dying = null;
		if ( GetComponent<Collider>() is { } collider ) collider.Enabled = false;
		if ( !Networking.IsHost ) return;
		var root = GameObject.Root;
		if ( root.GetComponentsInChildren<CommanderKeen>().Any( keen => !keen.Dead ) ) return;
		foreach ( var obj in Scene.FindAllWithTag( MovableSector.TagFor( DoorTag ) ) )
			if ( obj.Root == root ) obj.GetComponent<MovableSector>()?.Start( SectorAction.DoorOpen );
	}
}
