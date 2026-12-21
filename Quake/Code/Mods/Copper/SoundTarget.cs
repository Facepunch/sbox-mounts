namespace Quake.Mods.Copper;

[Hide]
public sealed class SoundTarget : Component
{
	[Property] public string[] Samples { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public float Attenuation { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public int Count { get; set; }
	[Property] public bool Cooperative { get; set; }
	[Property] public bool Shuffle { get; set; }
	[Property] public bool OnPlayer { get; set; }
	private int last;
	private bool spent;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || spent || Samples is not { Length: > 0 } ) return;
		if ( Samples.Length > 1 )
		{
			if ( Shuffle )
			{
				// Copper gives the final slot a weight of 0.98 and excludes the last one played.
				int choices = Samples.Length - 1;
				float weight = last == choices ? choices : choices - 0.02f;
				int pick = System.Math.Min( choices - 1, (int)Game.Random.Float( 0, weight ) );
				last = pick < last ? pick : pick + 1;
			}
			else last = (last + 1) % Samples.Length;
		}
		var position = WorldPosition;
		if ( OnPlayer && user.IsValid() && user.GetComponent<PlayerController>().IsValid() )
			position = user.WorldPosition + Vector3.Up * (Delay > 0 ? 28 : 24);
		if ( Samples[last] is { } path ) MapAudio.Play( path, position, Volume, System.MathF.Max( 0, Delay ), Attenuation );
		if ( Count == -4 ) Count = PlayerCount.ForMode( Cooperative );
		if ( Count > 0 && --Count == 0 )
		{
			spent = true;
			GameObject.Destroy();
		}
	}
}
