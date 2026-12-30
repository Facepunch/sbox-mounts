using System;

namespace CrueltySquad;

/// <summary>
/// The open pairs of portals in a scene: the Portal mount's (Source1.Portals.PortalSurface), whose code is another mount's
/// and so is found through the type library. Each one's forward is the way it faces, and its up the top of the oval.
/// </summary>
static class CrueltySquadPortals
{
	/// <summary>Half its width and height, in units (PortalSurface.HalfWidth and HalfHeight).</summary>
	public const float HalfWidth = 32, HalfHeight = 54;

	/// <summary>One portal, and where the other of the pair is.</summary>
	public sealed record End( Transform At, Transform Other )
	{
		public Vector3 Normal => At.Rotation.Forward;
		public End Reverse => new( Other, At );

		/// <summary>In a floor or a ceiling, not a wall.</summary>
		public bool Level => MathF.Abs( Normal.z ) > 0.7f;
		public bool Floor => Normal.z > 0.7f;

		Rotation Turn => Other.Rotation * Rotation.FromYaw( 180 ) * At.Rotation.Inverse;
		public Vector3 Through( Vector3 point ) => Other.Position + Turn * (point - At.Position);
		public Vector3 ThroughDirection( Vector3 direction ) => Turn * direction;
	}

	const string TypeName = "Source1.Portals.PortalSurface";
	static readonly List<End> Ends = [];
	static Scene _scene;
	static RealTimeSince _sinceLooked = 10, _sinceSearched = 10;
	static TypeDescription _type;
	static PropertyDescription _linked;

	/// <summary>Looked for again every tenth of a second at most.</summary>
	public static List<End> Open( Scene scene )
	{
		if ( _scene == scene && _sinceLooked < 0.1f )
			return Ends;
		if ( _scene != scene )
		{
			_scene = scene;
			_type = null;
			_sinceSearched = 10;
		}
		_sinceLooked = 0;
		Ends.Clear();

		if ( _type is null )
		{
			if ( _sinceSearched < 2 )
				return Ends;
			_sinceSearched = 0;
			_type = TypeLibrary.GetTypes().FirstOrDefault( t => t.FullName == TypeName );
			_linked = _type?.GetProperty( "Linked" );
			if ( _linked is null )
			{
				_type = null;
				return Ends;
			}
		}

		try
		{
			foreach ( var portal in scene.GetAllComponents( _type.TargetType ) )
			{
				if ( portal.IsValid() && portal.Active && _linked.GetValue( portal ) is Component other && other.IsValid() && other.Active )
					Ends.Add( new End( portal.WorldTransform.WithScale( 1 ), other.WorldTransform.WithScale( 1 ) ) );
			}
		}
		catch ( Exception e )
		{
			Ends.Clear();
			_type = null; // its code was loaded again, perhaps: look for it afresh
			Log.Warning( $"Cruelty Squad: can't read the portals: {e.Message}" );
		}
		return Ends;
	}
}
