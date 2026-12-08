using Sandbox;

namespace UnrealEngine2.Postal2;

public class MapBreakable : Component, Component.IDamageable
{
	[Property] public float Health { get; set; }
	[Property] public float Threshold { get; set; }
	[Property] public bool TriggerOnly { get; set; }
	[Property] public Model BrokenModel { get; set; }
	[Property] public GameObject Effect { get; set; }
	[Property] public string BreakSound { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( UpdateBrokenModel ) )] bool Broken { get; set; }

	[Property] public string DamageTag { get; set; }
	[Property] public bool ExcludeDamageTag { get; set; }

	protected virtual bool IsGlass => false;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Broken || TriggerOnly || hit.Damage <= Threshold ) return;
		if ( DamageTag is not null && hit.Tags.Has( DamageTag ) == ExcludeDamageTag ) return;
		if ( IsGlass && (hit.Tags.Has( "burn" ) || hit.Tags.Has( "shock" ) || hit.Tags.Has( "anthrax" )) ) return;
		Health -= hit.Damage;
		if ( Health > 0 ) return;
		Broken = true;
		PlayBreak();
	}

	void UpdateBrokenModel( bool previous, bool broken )
	{
		if ( !broken ) return;
		if ( GetComponent<ModelCollider>() is { } collider )
		{
			if ( !IsGlass && BrokenModel is not null ) collider.Model = BrokenModel;
			else collider.Enabled = false;
		}
		if ( GetComponent<ModelRenderer>() is { } renderer )
		{
			if ( BrokenModel is not null ) renderer.Model = BrokenModel;
			else renderer.Enabled = false;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBreak()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Effect.IsValid() ) Effect.Clone( WorldPosition );
		if ( BreakSound is not null && SoundFile.Load( BreakSound ) is { } sample
			&& Sound.PlayFile( sample, pitch: Game.Random.Float( 0.96f, 1.76f ) ) is { } sound && sound.IsValid() )
			sound.Position = WorldPosition;
	}
}
