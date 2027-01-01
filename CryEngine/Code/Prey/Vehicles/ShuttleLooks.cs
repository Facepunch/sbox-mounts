using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Audio;
using Prey.Formats;
using Prey.Maps;

namespace Prey.Vehicles;

/// <summary>What there is to see and hear of a shuttle besides itself: what comes out of its engines, how they sound, and its lamps. Every machine has its own.</summary>
internal sealed class ShuttleLooks
{
	const string Running = "Play_Env_ShuttleBay_EscapePod", Deep = "Play_Env_LowBass_DarkEngine_01", Boost = "Play_Evnt_SB_EscapePod_Launch_One";

	/// <summary>The middles of its three rockets at their rear end, in metres to the right, ahead and up.</summary>
	static readonly (float X, float Y, float Z)[] Rockets = { (-3.26f, -19.9f, 3.25f), (0.12f, -19.9f, 4.65f), (3.26f, -19.9f, 3.25f) };

	/// <summary>How large the flames are as the engines idle, at full speed and with the boost. The game's are for a small escape pod.</summary>
	static readonly float[] Sizes = { 1.3f, 3.2f, 4.8f };

	/// <summary>Where the level has lamps in it that light more than a corner, and how far those reach in metres.</summary>
	static readonly (float X, float Y, float Z, float Far)[] Lamps = { (0, 5.45f, 4.4f, 6), (0, 1.57f, 4.4f, 6), (0, -0.9f, 4.4f, 9), (0, -11.0f, 5.0f, 9) };

	readonly Shuttle shuttle;
	readonly List<GameObject> nozzles = new(), lamps = new();
	EffectPlayer[] flames;
	SoundSource engine;
	int strength = -1;
	bool loading, over, boosted;
	RealTimeSince roared = 100;
	float loud;

	public ShuttleLooks( Shuttle shuttle )
	{
		this.shuttle = shuttle;
		foreach ( var (x, y, z) in Rockets )
		{
			// The game's flame goes up from where it is
			nozzles.Add( Make( "Nozzle", ShuttleSource.At( x, y, z ).WithRotation( Rotation.FromPitch( -90 ) ) ) );
		}
		foreach ( var (x, y, z, far) in Lamps )
		{
			var lamp = Make( "Lamp", ShuttleSource.At( x, y, z ) );
			var light = lamp.AddComponent<PointLight>();
			light.LightColor = new Color( 1, 0.791f, 0.402f ) * 1.6f;
			light.Radius = far * Space.Metre;
			light.Shadows = false;
			lamps.Add( lamp );
		}
	}

	GameObject Make( string name, Transform at )
	{
		var go = new GameObject( shuttle.GameObject, true, name );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalTransform = at;
		return go;
	}

	public void Update()
	{
		Burn();
		Sound();
	}

	void Burn()
	{
		float works = shuttle.Engines;
		int now = works < 0.2f ? -1 : works < 0.75f ? 0 : works < 1.35f ? 1 : 2;
		if ( now == strength )
			return;
		strength = now;
		PutOut();
		if ( now >= 0 )
		{
			flames = nozzles.Select( x =>
			{
				var flame = EffectPlayer.At( shuttle.Scene, x.LocalTransform.WithPosition( x.WorldPosition ).WithRotation( Rotation.Identity ), x, 0, Sizes[now], ShuttleFlame.Name );
				if ( flame is not null )
					flame.Pinned = true;
				return flame;
			} ).ToArray();
		}
	}

	void PutOut()
	{
		foreach ( var flame in flames ?? Array.Empty<EffectPlayer>() )
		{
			if ( flame.IsValid() )
				flame.Stop();
		}
		flames = null;
	}

	void Sound()
	{
		if ( engine is null )
		{
			if ( !loading )
				_ = Load();
			return;
		}
		float works = shuttle.Engines;
		loud = MathX.Lerp( loud, works, 1 - MathF.Exp( -Time.Delta * 2.5f ) );
		if ( shuttle.Scene.Camera is { } camera )
			engine.Position = Nearest( camera.WorldPosition );
		engine.Loudness = Math.Clamp( loud * 0.9f, 0, 1.4f );

		bool boost = works > 1.35f;
		if ( boost && !boosted && roared > 5 )
		{
			engine.Play( Boost );
			roared = 0;
		}
		boosted = boost;
		if ( works > 0.05f && !engine.Active )
		{
			engine.Play( Running );
			engine.Play( Deep );
		}
		else if ( works <= 0.05f && loud < 0.03f && engine.Active )
			engine.Stop( 0.5f );
		engine.Update();
	}

	/// <summary>
	/// It's heard from wherever of it is the closest, as it's too long to be heard from a single spot. In the cockpit that's from behind.
	/// </summary>
	Vector3 Nearest( Vector3 ear )
	{
		var its = shuttle.WorldTransform.PointToLocal( ear ) / Space.Metre;
		return shuttle.WorldTransform.PointToWorld( new Vector3( Math.Clamp( its.x - 4, -19, 8 ), Math.Clamp( its.y, -3, 3 ), Math.Clamp( its.z, 2, 5 ) ) * Space.Metre );
	}

	async System.Threading.Tasks.Task Load()
	{
		loading = true;
		if ( PreyGameMount.Current is not { } host || await host.GetSounds() is not { } shelf )
			return;
		await shelf.Prepare( new[] { Running, Deep, Boost } );
		await GameTask.MainThread();
		if ( !over && shuttle.IsValid() )
			engine = new SoundSource( shelf ) { Loudness = 0, Ceiling = 0.8f };
	}

	public void End()
	{
		over = true;
		PutOut();
		engine?.Stop();
		engine = null;
		foreach ( var its in nozzles.Concat( lamps ) )
		{
			if ( its.IsValid() )
				its.Destroy();
		}
	}
}

/// <summary>
/// What comes out of the engines. The game never has this shuttle fly, but an escape pod leaves from the same bay, and has a flame of its
/// own for that.
/// </summary>
internal static class ShuttleFlame
{
	public const string Name = Library + "." + Own;
	const string Library = "LevelShared", Own = "Cinematic.ShuttleBay.Escape_Pod_Booster";

	/// <summary>Any thread. Null for anything but that flame, or when the game hasn't got it.</summary>
	public static ParticleLayer Read( PreyGameMount host, string name )
	{
		if ( !Name.Equals( name, StringComparison.OrdinalIgnoreCase ) || host.Files.Read( $"Libs/Particles/{Library}.xml" ) is not { } data )
			return null;
		var its = CryXml.Read( data ).Children.FirstOrDefault( x => Own.Equals( x["Name"], StringComparison.OrdinalIgnoreCase ) );
		if ( its is null )
			return null;
		Blue( its );
		return ParticleLayer.Read( its );
	}

	/// <summary>The game leaves out how blue its colours are where that's all the way. Without it these would be green.</summary>
	static void Blue( CryXml its )
	{
		if ( its["Color"] is { } color && color.StartsWith( "(x=", StringComparison.Ordinal ) && color.EndsWith( ')' ) && !color.Contains( "z=" ) )
			its.Attributes["Color"] = color[..^1] + ",z=1)";
		foreach ( var child in its.Children )
			Blue( child );
	}
}
