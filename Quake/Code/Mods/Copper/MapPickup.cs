namespace Quake.Mods.Copper;

public abstract class MapPickup : BaseInventoryItem
{
	[Property] public bool Suspended { get; set; }
	[Property] public bool StartsHidden { get; set; }
	[Property] public bool RegeneratesOnUse { get; set; }
	[Property] public bool Cooperative { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public int Count { get; set; }
	[Property] public string RespawnSound { get; set; }

	[Sync( SyncFlags.FromHost )] private bool Available { get; set; }
	private bool awaitingFirstUse;
	[Property] public Doo OnPickup { get; set; }

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		awaitingFirstUse = StartsHidden;
		SetAvailable( !awaitingFirstUse );
		if ( Suspended ) return;

		var start = WorldPosition + Vector3.Up * 6;
		var hull = GetComponent<BoxCollider>( true );
		var bounds = BBox.FromPositionAndSize( hull.Center, hull.Scale );
		var ground = Scene.Trace.Box( bounds, start, start + Vector3.Down * 256 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) WorldPosition = ground.EndPosition;
		else if ( this is KeyPickup or Sigil ) WorldPosition = start;
		else GameObject.Destroy();
	}

	public void Activate()
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		if ( !awaitingFirstUse && Wait > 0 )
		{
			Wait = 0;
			return;
		}
		awaitingFirstUse = false;
		Respawn();
	}

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		Available && inventory.GetComponentInParent<PlayerController>() is { } player
		&& !(player.Body.IsValid() && player.Body.Tags.Has( "noclip" )) && CampaignLoadout.Vitals( player ) is { Health: > 0 };

	protected sealed override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || !OnCanPickup( inventory ) ) return false;
		Available = false;
		if ( !GiveTo( inventory ) )
		{
			Available = true;
			return false;
		}
		var output = OnPickup;
		Collected();
		inventory.RunDoo( output, c => c.SetArgument( "user", inventory.GameObject ) );
		return false;
	}

	protected abstract bool GiveTo( BaseInventoryComponent inventory );

	protected virtual void Collected()
	{
		if ( Count == -4 ) Count = PlayerCount.ForMode( Cooperative );
		if ( (Count > 0 && --Count == 0) || (Wait == 0 && !RegeneratesOnUse) )
		{
			GameObject.Destroy();
			return;
		}
		SetAvailable( false );
		if ( Wait > 0 ) _ = Restock( Wait );
	}

	private async Task Restock( float delay )
	{
		var renderer = GetComponent<ModelRenderer>( true );
		renderer.Tint = renderer.Tint.WithAlpha( 0.2f );
		renderer.Enabled = true;
		TimeUntil ready = delay;
		if ( delay > 2.45f ) await GameTask.DelaySeconds( delay - 2.45f );
		while ( this.IsValid() && !GameObject.IsDestroyed && Wait > 0 && ready > 0 )
		{
			renderer.Tint = renderer.Tint.WithAlpha( 0.5f - ((float)ready % 0.5f) );
			await GameTask.DelaySeconds( System.MathF.Min( 0.05f, ready ) );
		}
		if ( !this.IsValid() || GameObject.IsDestroyed ) return;
		if ( Wait > 0 ) Respawn();
		else GameObject.Destroy();
	}

	private void Respawn()
	{
		var renderer = GetComponent<ModelRenderer>( true );
		renderer.Tint = renderer.Tint.WithAlpha( 1 );
		SetAvailable( true );
		if ( RespawnSound is not null ) MapAudio.Play( RespawnSound, WorldPosition );
	}

	protected void SetAvailable( bool value )
	{
		Available = value;
		GetComponent<BoxCollider>( true ).Enabled = value;
		GetComponent<ModelRenderer>( true ).Enabled = value;
	}
}
