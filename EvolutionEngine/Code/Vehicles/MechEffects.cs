using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The effects of a Necramech, its gun and its fists.</summary>
internal sealed class MechEffects
{
	public const string MuzzleBone = "GAME_C1_MUZZLE";

	const string Sequences = "/Lotus/Sounds/Vehicles/NechroMech/";
	const string Fist = "/Lotus/Types/Enemies/Orokin/Entrati/EntratiTech/NechroTech/NechroTechFist";
	/// <summary>How far around a hit its surface is looked for.</summary>
	const float SurfaceReach = 8;

	readonly VehicleEffects _effects;
	readonly FxAnchor _anchor;
	readonly PlacedEffect[] _always;
	readonly PlacedEffect _hover, _slide, _breakdown;
	readonly string _muzzle, _beam, _shotHit, _punchHit;

	/// <param name="path">The entry of the mech in Packages.bin.</param>
	public MechEffects( WarframeMount mount, FxAnchor anchor, string path )
	{
		_anchor = anchor;
		_effects = new( anchor );
		var library = mount.Effects;
		var mech = library.Find( path );
		_always = PlacedEffect.List( library, mech, "AttachedFX" );
		_hover = Thruster( "NechroMechHoverSeq" );
		_slide = Thruster( "NechroMechSlideSeq" );
		if ( mech?.List( "ParticleEvents" ) is var (folder, events) ) _breakdown = PlacedEffect.Read( folder, events.FirstOrDefault( x => x["EventName"]?.Value == "Stagger" ), "ParticleSys", "Bone" );

		_shotHit = HitEffect( WarframeVehicles.MechGun );
		_punchHit = HitEffect( Fist );
		var gun = library.Find( WarframeVehicles.MechGun + "Attachment" );
		// The gun also has a charged shot, which is its second way to fire.
		_muzzle = gun?.List( "OnEnter" ).Items.Where( x => x["state"]?.Value == "WS_FIRE" && x["activeBehaviorIndexIgnoreList"]?.Children.Any( y => y.Value == "0" ) != true )
			.SelectMany( x => x["effectsToCreate"]?.Children ?? [] ).Select( x => x["Type"]?.Value ).FirstOrDefault( PropertyNode.IsSet );
		_beam = gun?["TracerBeamChild"]?["Type"]?.Value;

		PlacedEffect Thruster( string sequence ) => PlacedEffect.Read( "/", library.Find( Sequences + sequence )?["ScriptInstance"], "_thrusterFxType" );

		string HitEffect( string weapon ) => !mount.PackagesBin.Contains( weapon ) ? null : mount.PackagesBin.Lineage( weapon )
			.Select( x => PropertyNode.Parse( mount.PackagesBin.ReadText( x ) ).Descendants.FirstOrDefault( y => y.Name == "hitEffect" && PropertyNode.IsSet( y.Value ) )?.Value ).FirstOrDefault( x => x is not null );
	}

	public void Update( bool driven, string motion )
	{
		foreach ( var effect in _always ) _effects.Keep( effect, driven );
		_effects.Keep( _hover, driven && motion == "boost" );
		_effects.Keep( _slide, driven && motion == "slide" );
	}

	/// <param name="normal">Of what was hit, or zero for nothing.</param>
	public void Shoot( Vector3 to, Vector3 normal )
	{
		if ( _anchor.Bone( MuzzleBone ) is not { } muzzle ) return;
		var scene = _anchor.Root.Scene;
		// The gun has no such bone. The game puts everything at the end of the barrel, which is what this one stands for.
		if ( _muzzle is not null ) FxPlayer.Attach( _anchor, _muzzle, MuzzleBone );
		if ( _beam is not null ) FxPlayer.Play( scene, _beam, new Transform( muzzle.Position, Rotation.LookAt( to - muzzle.Position ) ), to );
		if ( !normal.IsNearZeroLength ) Hit( _shotHit, to, normal );
	}

	/// <param name="normal">Back to the mech.</param>
	public void Punch( Vector3 at, Vector3 normal ) => Hit( _punchHit, at, normal );

	/// <summary>Finds the surface on each computer, which is cheaper than to send it.</summary>
	void Hit( string effect, Vector3 position, Vector3 normal )
	{
		if ( effect is null ) return;
		var scene = _anchor.Root.Scene;
		var trace = scene.Trace.Ray( position + normal * SurfaceReach, position - normal * SurfaceReach ).IgnoreGameObjectHierarchy( _anchor.Root.Root ).WithoutTags( "trigger", "playercontroller", "playerclip" ).UseHitboxes( true ).Run();
		FxPlayer.Hit( scene, effect, position, normal, trace.Surface, trace.GameObject );
	}

	/// <param name="effect">What a foot has for each material.</param>
	public void Step( string effect, SceneTraceResult ground )
	{
		if ( ground.Hit && !ground.StartedSolid ) FxPlayer.Hit( _anchor.Root.Scene, effect, ground.HitPosition, ground.Normal, ground.Surface, ground.GameObject );
	}

	/// <summary>The game has no effect for the end of a mech. This is the one for when it breaks down.</summary>
	public void Explode() => _effects.Leave( _breakdown );
	public void Stop() => _effects.Stop();
}
