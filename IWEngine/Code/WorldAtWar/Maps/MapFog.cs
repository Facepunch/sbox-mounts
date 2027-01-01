namespace IWEngine.WorldAtWar;

/// <summary>The fog of a map, and the thicker one that rolls in when hellhounds are coming.</summary>
[Hide]
public sealed class MapFog : Component
{
	/// <summary>How long that takes to come and to go.</summary>
	const float InTime = 7, OutTime = 6;
	/// <summary>The game says how far away half of everything is hidden. The engine wants to know where all of it is.</summary>
	const float Whole = 4, Curve = 0.8f;

	/// <param name="Start">Where it begins.</param>
	/// <param name="Half">How far behind that half of everything is hidden.</param>
	/// <param name="Height">So far above its floor only half of it is left.</param>
	readonly record struct Look( float Start, float Half, float Height, float Floor, Color Color );

	/// <summary>The id of the map.</summary>
	[Property] public string Map { get; set; }

	/// <summary>How much of the hounds' fog there is.</summary>
	internal float Share { get; private set; }

	static Look Usual( string map ) => map switch
	{
		"verruckt" => new( 167, 416, 200, 124, new( 0.46f, 0.38f, 0.29f ) ),
		"shi_no_numa" => new( 404.39f, 1543.52f, 460.33f, -244.014f, new( 0.65f, 0.84f, 0.79f ) ),
		"der_riese" => new( 440, 3200, 225, 64, new( 0.533f, 0.717f, 1 ) ),
		_ => new( 165, 835, 200, 75, new( 0.5f, 0.5f, 0.5f ) )
	};

	static Look Hounds( string map ) => map == "shi_no_numa" ? new( 729.34f, 971.99f, 338.336f, 398.623f, new( 0.58f, 0.6f, 0.56f ) ) : new( 229, 200, 380, 200, new( 0.16f, 0.204f, 0.274f ) );

	protected override void OnUpdate()
	{
		if ( GetComponent<GradientFog>( true ) is not { } fog ) return;
		bool comes = ZombiesMode.Current is { IsFoggy: true };
		Share = Math.Clamp( Share + (comes ? Time.Delta / InTime : -Time.Delta / OutTime), 0, 1 );
		var (from, to) = (Usual( Map ), Hounds( Map ));
		float mix( float a, float b ) => MathX.Lerp( a, b, Share );
		fog.Enabled = true;
		var color = Color.Lerp( from.Color, to.Color, Share );
		fog.Color = new( RealLight.Linear( color.r ), RealLight.Linear( color.g ), RealLight.Linear( color.b ) );
		fog.StartDistance = mix( from.Start, to.Start );
		fog.EndDistance = fog.StartDistance + mix( from.Half, to.Half ) * Whole;
		fog.FalloffExponent = Curve;
		fog.Height = mix( from.Height, to.Height ) * Whole;
		fog.VerticalFalloffExponent = 1;
		WorldPosition = Vector3.Up * mix( from.Floor, to.Floor );
	}
}
