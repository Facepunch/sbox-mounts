using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

public partial class GameMount
{
	// Shared by normal meshes and morph paths. One material per requested
	// robot bitmap, no per-actor material copies or lighting state.
	readonly Dictionary<int, Material> _robotMaterials = [];
	internal Material RobotMaterial( int bitmap )
	{
		if ( _robotMaterials.TryGetValue( bitmap, out var mat ) ) return mat;
		var header = Pig.Bitmaps[bitmap];
		var color = Texture.Load( TexturePath( bitmap ) );
		if ( color is not { IsError: false } ) throw new InvalidDataException( header.Name );
		string name = $"descent_robot_{bitmap}";
		var indices = Texture.Create( header.Width, header.Height, ImageFormat.I8 ).WithName( name )
			.WithData( Pig.DecodeBitmap( header ) ).Finish();
		mat = Material.Create( name, "shaders/descent_robot.shader" );
		mat.Attributes.Set( "NeedsLightProbe", true );
		mat.Attributes.Set( "UsesBakedLightingFromProbe", true );
		mat.Set( "g_tColor", color );
		mat.Set( "g_tIndices", indices );
		mat.Set( "g_tFade", MineFade() );
		mat.Set( "g_flUnlit", (header.Flags & 4) != 0 ? 1f : 0f );
		mat.Set( "g_flCutout", (header.Flags & 3) != 0 ? 1f : 0f );
		return _robotMaterials[bitmap] = mat;
	}
}

// Mutable interpolation state belongs to the actor, including guest proxies.
// Its segment hint never affects navigation or simulation.
internal struct ModelLight
{
	internal DescentLevel Level;
	internal int Segment;
	internal float Ambient;
	internal Vector3 Applied;
}

public sealed partial class DescentRobot
{
	internal ModelLight Lighting;
	internal void ResetModelLight()
	{
		WriteLight( default );
		Lighting = default;
	}

	internal void WriteLight( Vector3 value )
	{
		if ( _parts == null ) return;
		if ( _morphDraw.IsValid() )
		{
			_morphDraw.Attributes.Set( "DescentRobotLight", value );
			Lighting.Applied = new Vector3( -1, 0, 0 );
			return;
		}
		if ( Lighting.Applied == value ) return;
		bool ready = true;
		foreach ( var part in _parts )
		{
			if ( !part.IsValid() || !part.SceneObject.IsValid() ) { ready = false; continue; }
			part.SceneObject.Attributes.Set( "DescentRobotLight", value );
		}
		if ( ready ) Lighting.Applied = value;
	}
}

public sealed partial class PyroGX
{
	internal ModelLight Lighting;
	Vector3 _localThrust;
	internal float EngineGlow => 0.2f + 0.8f * DescentRobot.QuickMagnitude( _entered ? _localThrust : _velocity / (50 * Scale) );

	internal void WriteLight( Vector3 value )
	{
		if ( Lighting.Applied == value || !_hull.IsValid() || !_hull.SceneObject.IsValid() ) return;
		_hull.SceneObject.Attributes.Set( "DescentRobotLight", value );
		Lighting.Applied = value;
	}

	internal void ResetModelLight()
	{
		WriteLight( default );
		Lighting = default;
	}
}

public sealed partial class DescentLevel
{
	sealed partial class LightView
	{
		bool _objectsLit;
		void ResetObjectLights()
		{
			_objectsLit = false;
			foreach ( var robot in _level.Scene.GetAllComponents<DescentRobot>() )
				if ( robot.Lighting.Level == _level ) robot.ResetModelLight();
			foreach ( var ship in _level.Scene.GetAllComponents<PyroGX>() )
				if ( ship.Lighting.Level == _level ) ship.ResetModelLight();
		}

		// LIGHTING.C compute_object_light. Slew the static component only,
		// then add this view's headlight and the mean of the eight vertices.
		bool SampleObject( Vector3 position, ref ModelLight state, out float light )
		{
			light = 0;
			bool owned = state.Level == _level;
			if ( !owned && state.Level.IsValid() ) return false;
			var point = _level.LocalPoint( position );
			int s = _mine.FindSegment( point, owned ? state.Segment : -1 );
			if ( s < 0 ) { state.Level = null; return owned; }
			state.Level = _level;
			state.Segment = s;
			float target = _mine.Segments.Span[s].Light;
			float step = 4 * Time.Delta;
			state.Ambient = owned ? state.Ambient + Math.Clamp( target - state.Ambient, -step, step ) : target;
			if ( _index[s] < 0 && owned ) return false;
			var delta = point - _eye;
			var view = new Point( delta.Dot( _right ), delta.Dot( _up ), delta.Dot( _forward ) );
			int falloff = Math.Max( 0, 4194304 - view.QuickLength() ) >> 5;
			float head = ((falloff * 3) >> 3) / 65536f;
			light = state.Ambient + head + Dynamic( s );
			return true;
		}

		void LightObjects()
		{
			_objectsLit = true;
			foreach ( var robot in _level.Scene.GetAllComponents<DescentRobot>() )
			{
				if ( !robot.Active || !SampleObject( robot.WorldPosition, ref robot.Lighting, out float light ) ) continue;
				float glow = 0.2f + 0.8f * DescentRobot.QuickMagnitude( robot.Velocity ) / (50 * PolyModelLoader.UnitScale);
				robot.WriteLight( robot.Lighting.Level == null ? default : new Vector3( light, glow, 1 ) );
			}
			foreach ( var ship in _level.Scene.GetAllComponents<PyroGX>() )
				if ( ship.Active && SampleObject( ship.WorldPosition, ref ship.Lighting, out float light ) )
					ship.WriteLight( ship.Lighting.Level == null ? default : new Vector3( light, ship.EngineGlow, 1 ) );
		}
	}
}
