namespace Quake.Mods.MachineGames;

[Hide]
public sealed class FogZone : Component
{
	[Property] public BBox Bounds { get; set; }
	[Property] public int Axis { get; set; }
	[Property] public Vector4 From { get; set; }
	[Property] public Vector4 To { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public bool TouchEnabled { get; set; } = true;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || !user.IsValid() || !user.GetComponent<PlayerController>().IsValid() ) return;
		using var recipient = user.Network.Owner is { } owner ? Rpc.FilterInclude( owner ) : null;
		StartFade();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void StartFade() => GetComponentInParent<FogTransition>()?.FadeTo( this );
}

[Hide]
public sealed class FogTransition : Component, Component.DontExecuteOnServer
{
	[Property] public FogZone[] Zones { get; set; } = [];
	[Property] public Fog Fog { get; set; }
	[Property] public Vector4 Initial { get; set; }
	private PlayerController player;
	private Vector4 current, fadeFrom;
	private FogZone lastTimed;
	private TimeSince elapsed;
	private bool fading;

	protected override void OnStart() => current = Initial;

	protected override void OnUpdate()
	{
		if ( !Fog.IsValid() ) return;
		if ( !player.IsValid() ) player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !player.IsValid() ) return;
		var feet = WorldTransform.PointToLocal( player.WorldPosition );
		var origin = feet + Vector3.Up * 24;
		var hull = new BBox( feet - new Vector3( 16, 16, 0 ), feet + new Vector3( 16, 16, 56 ) );
		for ( int i = 0; i < Zones.Length; ++i )
		{
			var zone = Zones[i];
			if ( !zone.IsValid() || !zone.TouchEnabled || !zone.Bounds.Overlaps( hull ) ) continue;
			if ( zone.Duration > 0 )
			{
				FadeTo( zone );
				break;
			}
			fading = false;
			lastTimed = null;
			int axis = zone.Axis;
			float t = ((origin[axis] - zone.Bounds.Mins[axis]) / zone.Bounds.Size[axis]).Clamp( 0, 1 );
			Set( zone.From + (zone.To - zone.From) * t );
			return;
		}
		if ( !fading ) return;
		var fade = lastTimed;
		if ( !fade.IsValid() )
		{
			fading = false;
			return;
		}
		float fraction = ((float)elapsed / fade.Duration).Clamp( 0, 1 );
		Set( fadeFrom + (fade.To - fadeFrom) * fraction );
		fading = fraction < 1;
	}

	internal void FadeTo( FogZone zone )
	{
		if ( lastTimed == zone ) return;
		lastTimed = zone;
		fadeFrom = current;
		elapsed = 0;
		fading = true;
	}

	private void Set( Vector4 value )
	{
		if ( current == value ) return;
		current = value;
		Apply( Fog, value );
	}

	internal static void Apply( Fog fog, Vector4 value )
	{
		fog.FogEnabled = fog.DistanceEnabled = value.x > 0;
		if ( value.x > 0 ) fog.AttenuationDistance = 64 / value.x;
		fog.Color = ((Color32)new Color( value.y, value.z, value.w )).ToColor( true );
	}
}
