namespace FromSoftware;

/// <summary>A door that opens once, like all of them in the game. None needs its key.</summary>
[Title( "Door" ), Category( "Dark Souls: Remastered" )]
public sealed class MapDoor : Component, Component.IPressable
{
	[Property] public SkinnedModelRenderer Body { get; set; }

	/// <summary>The animation that opens it.</summary>
	[Property] public string Clip { get; set; }

	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnOpenChanged ) )] public bool IsOpen { get; set; }

	protected override void OnStart()
	{
		Body.UseAnimGraph = false;
		Body.Sequence.Name = Clip;
		Body.Sequence.Looping = false;
		Body.Sequence.Time = IsOpen ? Body.Sequence.Duration : 0;
		Body.PlaybackRate = 0;
		UpdateCollision();
	}

	void OnOpenChanged( bool before, bool now )
	{
		if ( Body.IsValid() ) Body.PlaybackRate = now ? 1 : 0;
		UpdateCollision();
	}

	/// <summary>What is solid does not turn with the door, so nothing is once it opens.</summary>
	void UpdateCollision()
	{
		if ( GetComponent<ModelCollider>( true ) is { } collider ) collider.Enabled = !IsOpen;
	}

	[Rpc.Host]
	public void Open() => IsOpen = true;

	bool IPressable.CanPress( IPressable.Event e ) => !IsOpen;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => IsOpen ? null : new IPressable.Tooltip( "Open", "door_open", "" );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( IsOpen ) return false;
		Open();
		return true;
	}
}
