namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class RuneCheck : Component
{
	[Property] public RuneProgress Progress { get; set; }
	[Property] public int Mask { get; set; }
	[Property] public bool Combined { get; set; }
	[Property] public bool Once { get; set; }
	[Property] public Doo OnMatch { get; set; }
	[Property] public Doo[] PerRune { get; set; } = new Doo[4];
	private bool spent;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || spent || Mask == 0 || !Progress.IsValid() ) return;
		int owned = Progress.Collected & Mask;
		if ( Combined )
		{
			if ( owned == Mask ) Fire( OnMatch, user );
			return;
		}

		for ( int i = 0; i < PerRune.Length; i++ )
			if ( (owned & (1 << i)) != 0 && PerRune[i] is { } output ) Fire( output, user );
	}

	private void Fire( Doo output, GameObject user )
	{
		spent = Once;
		this.RunDoo( output, c => c.SetArgument( "user", user ) );
	}
}
