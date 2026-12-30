using System;
using Sandbox.Audio;
using Sandbox.Rendering;

namespace CrueltySquad;

/// <summary>
/// Having your head under water in a level (Player.gd's Water_Check): PaletteLimiter.shader's water look, the view swaying
/// and turned blue in 16 steps a colour, and the Water_Effect bus's low-pass filter at 250 Hz on everything you hear,
/// music and all.
/// </summary>
public sealed partial class CrueltySquadUnderwater : BasePostProcess<CrueltySquadUnderwater>
{
	const string ShaderPath = "shaders/crueltysquad/csq_underwater.shader";

	/// <summary>The buses Water_Effect takes in the game (Music and SFX) as s&box has them.</summary>
	static readonly string[] Muffled = ["Game", "Music"];

	static Material _material;
	readonly List<(Mixer Mixer, LowPassProcessor Filter)> _filters = [];
	bool _under;

	/// <summary>
	/// Whether a point is in water of any kind: the levels', or on any other map s&box's own water and whatever trigger is
	/// tagged "water", which is how it and the other mounts mark theirs.
	/// </summary>
	public static bool InAnyWater( Scene scene, Vector3 position )
	{
		if ( InWater( position ) )
			return true;
		if ( scene is null || CrueltySquadQuietWater.All.Count > 0 )
			return false;
		return scene.Trace.Ray( position, position + Vector3.Up ).WithTag( "water" ).HitTriggersOnly().Run().StartedSolid
			|| WaterBody.Find( scene, position ).IsValid();
	}

	/// <summary>Whether a point is in any of the levels' water.</summary>
	public static bool InWater( Vector3 position )
	{
		foreach ( var water in CrueltySquadQuietWater.All )
		{
			if ( water.IsValid() && water.Contains( position ) )
				return true;
		}
		return false;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || Scene.IsEditor )
			return;

		var under = Scene.Camera.IsValid() && InWater( Scene.Camera.WorldPosition );
		if ( under != _under )
		{
			_under = under;
			if ( under )
				Muffle();
			else
				Clear();
		}

		// The sandbox game's own water adds its small-space echo to what's heard under it, which the game hasn't.
		if ( _under && Mixer.FindMixerByName( "Game" ) is { } game )
		{
			foreach ( var processor in game.GetProcessors() )
			{
				if ( processor is DspProcessor echo && echo.Effect.Name == "water.small" )
					game.RemoveProcessor( processor );
			}
		}
	}

	void Muffle()
	{
		Clear();
		foreach ( var name in Muffled )
		{
			if ( Mixer.FindMixerByName( name ) is not { } mixer )
				continue;
			var filter = new LowPassProcessor { Frequency = 250, Resonance = 0.5f };
			mixer.AddProcessor( filter );
			_filters.Add( (mixer, filter) );
		}
	}

	void Clear()
	{
		foreach ( var (mixer, filter) in _filters )
			mixer.RemoveProcessor( filter );
		_filters.Clear();
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		_under = false;
		Clear();
	}

	public override void Render()
	{
		if ( !_under )
			return;
		_material ??= Material.FromShader( ShaderPath );
		if ( _material is not null )
			Blit( BlitMode.WithBackbuffer( _material, Stage.AfterPostProcess, 100, false ), "Cruelty Squad underwater" );
	}
}
