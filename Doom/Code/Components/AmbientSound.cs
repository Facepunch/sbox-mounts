namespace Doom;

public sealed class AmbientSound : Component
{
	internal sealed record Definition( int EditorId, string AssetName, string Sound, int Duration, bool Repeat, bool Global )
		: ThingType( EditorId, AssetName, ThingCategory.Decoration, null, Radius: 8 );

	[Property] public SoundEvent Clip { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public bool Repeat { get; set; }
	[Property] public bool Global { get; set; }
	[Property] public float UnitScale { get; set; }
	private bool awake;
	private TimeUntil next;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || next > 0 ) return;
		if ( Clip is null ) { Enabled = false; return; }
		if ( !awake )
		{
			next = 4f / 35;
			var eye = WorldPosition + Vector3.Up * (12 * UnitScale);
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				var delta = (player.EyePosition - eye).WithZ( 0 );
				if ( delta.Dot( WorldRotation.Forward ) < 0 && delta.LengthSquared > (64 * UnitScale) * (64 * UnitScale) ) continue;
				if ( Scene.Trace.Ray( eye, player.EyePosition ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "npc", "player" ).Run().Hit ) continue;
				awake = true;
				break;
			}
			if ( !awake ) return;
		}
		MapAudio.Play( Clip, Global ? null : WorldPosition );
		if ( Repeat ) next = Interval;
		else Enabled = false;
	}
}
