using System;

namespace EvolutionEngine;

/// <summary>
/// Fits a Warframe to the skeleton of a player's body, so that it moves with every animation that players have. Limbs are turned and
/// stretched until their joints are where those of the player are. The torso is moved as a whole, which keeps armour in shape.
/// </summary>
internal sealed class SuitFit
{
	enum Method
	{
		/// <summary>Follows the bone, but keeps the shape that its parent gives.</summary>
		None,
		Torso,
		/// <summary>From one joint to the next.</summary>
		Limb,
		Hand,
		/// <summary>Stays flat on the ground.</summary>
		Foot,
		/// <summary>Moved to the joint without turning.</summary>
		Joint
	}

	/// <param name="Bone">The player's bone. What follows it is fixed to another one if the body lacks it.</param>
	/// <param name="Next">The joint in the game that a limb leads to.</param>
	readonly record struct Link( string Bone, Method Method = Method.None, string Next = null, string Otherwise = null );

	/// <summary>Moves points from the Warframe to the player's body.</summary>
	/// <param name="Along">The direction in the Warframe that has a scale of its own.</param>
	readonly record struct Move( Vector3 From, Vector3 To, Rotation Turn, float Scale, Vector3 Along, float AlongScale )
	{
		public Vector3 Point( Vector3 point )
		{
			var offset = point - From;
			return To + Turn * (offset * Scale + Along * (Vector3.Dot( offset, Along ) * (AlongScale - Scale)));
		}
	}

	static readonly Dictionary<string, Link> Links = MakeLinks();

	readonly Move[] _moves;
	/// <summary>The place of a bone in the player's skeleton that each bone of the Warframe follows.</summary>
	readonly int[] _targets;

	static Dictionary<string, Link> MakeLinks()
	{
		var links = new Dictionary<string, Link>( StringComparer.OrdinalIgnoreCase )
		{
			["GAME_C1_ROOT"] = new( "pelvis", Method.Torso ),
			["GAME_C1_HIP1"] = new( "pelvis" ),
			["GAME_C1_SPINE1"] = new( "spine_0" ),
			["GAME_C1_SPINE3"] = new( "spine_1" ),
			["GAME_C1_SPINE5"] = new( "spine_2" ),
			["GAME_C1_NECK1"] = new( "neck_0", Method.Limb, "GAME_C1_HEAD1" ),
			["GAME_C1_HEAD1"] = new( "head", Method.Joint )
		};
		foreach ( var (game, side) in new[] { ("L1", "L"), ("R1", "R") } )
		{
			void Add( string name, string bone, Method method = Method.None, string next = null, string otherwise = null )
				=> links[$"GAME_{game}_{name}"] = new( $"{bone}_{side}", method, next is null ? null : $"GAME_{game}_{next}", otherwise is null ? null : $"{otherwise}_{side}" );
			Add( "CLAV1", "clavicle", Method.Limb, "ARM1" );
			Add( "ARM1", "arm_upper", Method.Limb, "ARM2" );
			Add( "ARM2", "arm_lower", Method.Limb, "ARM3" );
			Add( "ARM3", "hand", Method.Hand, "FINGER4" );
			// These share the turn of the hand, so that sleeves do not wring.
			links[$"GAME_{game}_TWIST1"] = new( $"arm_upper_{side}_twist0", Otherwise: $"arm_upper_{side}" );
			links[$"GAME_{game}_TWIST2"] = new( $"arm_lower_{side}_twist1", Otherwise: $"arm_lower_{side}" );
			Add( "LEG1", "leg_upper", Method.Limb, "LEG2" );
			Add( "LEG2", "leg_lower", Method.Limb, "LEG3" );
			Add( "LEG3", "ankle", Method.Foot, "LEG4" );
			Add( "LEG4", "ball" );
			string[] fingers = ["index", "middle", "ring", "pinky", "thumb"];
			for ( int finger = 0; finger < fingers.Length; finger++ )
				for ( int joint = 0; joint < 3; joint++ )
					Add( $"FINGER{finger * 3 + joint + 1}", $"finger_{fingers[finger]}_{joint}", joint < 2 ? Method.Limb : Method.Joint,
						joint < 2 ? $"FINGER{finger * 3 + joint + 2}" : null, fingers[finger] == "pinky" ? $"finger_ring_{joint}" : "hand" );
		}
		return links;
	}

	/// <param name="bones">Of the Warframe. Parents come before their children.</param>
	/// <param name="places">Where those are, in the engine's space and inches.</param>
	/// <param name="body">The bones of the player's body, in the order of the model.</param>
	public SuitFit( List<RigBone> bones, Vector3[] places, IReadOnlyList<(string Name, Vector3 Position)> body )
	{
		var slots = body.Select( ( x, i ) => (x.Name, i) ).ToDictionary( x => x.Name, x => x.i );
		var game = new Dictionary<string, Vector3>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < bones.Count; i++ ) game[bones[i].Name] = places[i];
		Vector3? Player( string bone ) => bone is not null && slots.TryGetValue( bone, out int slot ) ? body[slot].Position : null;
		Vector3? PlayerAt( string joint ) => joint is not null && Links.TryGetValue( joint, out var link ) ? Player( link.Bone ) : null;
		Vector3? Game( string joint ) => joint is not null && game.TryGetValue( joint, out var place ) ? place : null;
		float Ratio( string from, string to )
			=> Game( from ) is { } a && Game( to ) is { } b && PlayerAt( from ) is { } c && PlayerAt( to ) is { } d && a.Distance( b ) > 0.01f ? c.Distance( d ) / a.Distance( b ) : 0;

		float size = Ratio( "GAME_L1_LEG1", "GAME_C1_NECK1" );
		if ( size <= 0 ) throw new InvalidDataException( "The model does not have the bones of a player" );

		_moves = new Move[bones.Count];
		_targets = new int[bones.Count];
		for ( int i = 0; i < bones.Count; i++ )
		{
			int parent = bones[i].Parent;
			bool isLinked = Links.TryGetValue( bones[i].Name, out var link );
			_moves[i] = parent < 0 ? new( default, default, Rotation.Identity, size, Vector3.Up, size ) : _moves[parent];
			_targets[i] = parent < 0 ? 0 : _targets[parent];
			if ( !isLinked ) continue;
			if ( slots.TryGetValue( link.Bone, out int slot ) || (link.Otherwise is not null && slots.TryGetValue( link.Otherwise, out slot )) ) _targets[i] = slot;
			if ( link.Method == Method.Torso ) _moves[i] = Torso() ?? _moves[i];
			if ( link.Method is Method.None or Method.Torso || Player( link.Bone ) is not { } to ) continue;

			var from = places[i];
			var before = _moves[i];
			var (gameNext, playerNext) = (Game( link.Next ), PlayerAt( link.Next ));
			if ( link.Method == Method.Joint || gameNext is not { } start || playerNext is not { } end || start.AlmostEqual( from ) || end.AlmostEqual( to ) )
			{
				// The head keeps upright, and the ends of fingers follow the joint before them.
				_moves[i] = new( from, to, before.Turn, size, before.Along, link.Bone == "head" ? size : before.AlongScale );
				continue;
			}
			var (own, goal) = (start - from, end - to);
			switch ( link.Method )
			{
				case Method.Limb:
					_moves[i] = new( from, to, Rotation.FromToRotation( (before.Turn * own).Normal, goal.Normal ) * before.Turn, size, own.Normal, goal.Length / own.Length );
					break;
				case Method.Foot:
					// The height of the ankle above the ground decides the height, so that soles and heels end up on it.
					_moves[i] = new( from, to, Rotation.FromToRotation( own.WithZ( 0 ).Normal, goal.WithZ( 0 ).Normal ), goal.WithZ( 0 ).Length / own.WithZ( 0 ).Length, Vector3.Up, to.z / from.z );
					break;
				case Method.Hand:
					var side = bones[i].Name.Contains( "_L1_" ) ? "L1" : "R1";
					string index = $"GAME_{side}_FINGER1", ring = $"GAME_{side}_FINGER7";
					var turn = Rotation.FromToRotation( (before.Turn * own).Normal, goal.Normal ) * before.Turn;
					if ( Game( index ) is { } a && Game( ring ) is { } b && PlayerAt( index ) is { } c && PlayerAt( ring ) is { } d )
						turn = Rotation.LookAt( goal, c - d ) * Rotation.LookAt( own, a - b ).Inverse;
					_moves[i] = new( from, to, turn, size, own.Normal, goal.Length / own.Length );
					break;
			}
		}

		Move? Torso()
		{
			if ( Game( "GAME_L1_LEG1" ) is not { } leftGame || Game( "GAME_R1_LEG1" ) is not { } rightGame || Game( "GAME_C1_NECK1" ) is not { } neckGame ) return null;
			if ( PlayerAt( "GAME_L1_LEG1" ) is not { } left || PlayerAt( "GAME_R1_LEG1" ) is not { } right || PlayerAt( "GAME_C1_NECK1" ) is not { } neck ) return null;
			var (hipsGame, hips) = ((leftGame + rightGame) / 2, (left + right) / 2);
			return new( hipsGame, hips, Rotation.Identity, size, Vector3.Up, (neck.z - hips.z) / (neckGame.z - hipsGame.z) );
		}
	}

	/// <summary>Moves a vertex that is in the engine's space, and makes it follow the player's bones.</summary>
	public void Apply( ref SkinVertex vertex, in RigVertex source )
	{
		var (position, normal, tangent) = (Vector3.Zero, Vector3.Zero, Vector3.Zero);
		var direction = new Vector3( vertex.Tangent.x, vertex.Tangent.y, vertex.Tangent.z );
		float total = 0;
		for ( int i = 0; i < 4; i++ )
		{
			var (bone, weight) = i switch
			{
				0 => (source.Bone0, source.Weight0),
				1 => (source.Bone1, source.Weight1),
				2 => (source.Bone2, source.Weight2),
				_ => (source.Bone3, source.Weight3)
			};
			if ( weight == 0 ) continue;
			var move = _moves[bone];
			position += move.Point( vertex.Position ) * weight;
			normal += move.Turn * vertex.Normal * weight;
			tangent += move.Turn * direction * weight;
			total += weight;
		}
		if ( total <= 0 ) return;
		vertex.Position = position / total;
		vertex.Normal = normal.Normal;
		vertex.Tangent = new Vector4( tangent.Normal, vertex.Tangent.w );
		vertex.BlendIndices = new Color32( Target( source.Bone0 ), Target( source.Bone1 ), Target( source.Bone2 ), Target( source.Bone3 ) );
	}

	byte Target( byte bone ) => (byte)_targets[bone];
}
