using System.Globalization;
using System.Text;

namespace Diesel;

/// <summary>Resolves NPC playback plans and representative clips through authored states and animation subsets.</summary>
sealed class AnimationStateClips( Func<string, string, byte[]> find )
{
	readonly Dictionary<(string Type, string Path), XmlNode> documents = [];

	XmlNode Read( string type, string path )
	{
		if ( string.IsNullOrEmpty( path ) ) throw new InvalidDataException( $"Missing {type} reference." );
		var key = (type, path);
		if ( documents.TryGetValue( key, out var document ) ) return document;
		var bytes = find( type, path ) ?? throw new InvalidDataException( $"Missing {type}: {path}" );
		return documents[key] = XmlNode.Parse( Encoding.UTF8.GetString( bytes ) );
	}

	public Dictionary<string, string> ForNpc( NpcDefinition npc )
		=> PlansForNpc( npc ).ToDictionary( p => p.Key, p => p.Value.Source );

	public Dictionary<string, NpcAnimationPlan> PlansForNpc( NpcDefinition npc )
	{
		var unit = Read( "unit", npc.Unit );
		var machine = Read( "animation_state_machine", unit.Element( "anim_state_machine" )?.Attribute( "name" ) );
		var globals = machine.Elements( "global" ).ToDictionary( n => n.Attribute( "name" ),
			n => Weight( n.Attribute( "value" ), new Dictionary<string, float>() ), StringComparer.Ordinal );
		string Variable( string extension, string name ) => unit.Element( "extensions" )?.Elements( "extension" )
			.FirstOrDefault( e => e.Attribute( "name" ) == extension )?.Elements( "var" )
			.FirstOrDefault( v => v.Attribute( "name" ) == name )?.Attribute( "value" );

		// The Sandbox adapter supplies posture/equipment, not animation filenames.
		globals["female"] = npc.Female ? 1 : 0;
		globals["ntl"] = npc.Civilian ? 1 : 0;
		globals["hos"] = 0;
		globals["cbt"] = npc.Civilian ? 0 : 1;
		if ( Variable( "movement", "_anim_global" ) is { Length: > 0 } family ) globals[family] = 1;
		bool shield = Variable( "base", "_default_weapon_id" ) == "shield";
		if ( !npc.Civilian )
		{
			var weapon = WeaponDefinition.Get( npc.Weapon );
			globals["shield"] = shield ? 1 : 0;
			globals["pistol"] = !shield && weapon.Slot == 1 ? 1 : 0;
			globals["rifle"] = !shield && weapon.Slot != 1 ? 1 : 0;
			// NPC reloads use four families, independent of player animation names.
			string reload = globals.ContainsKey( weapon.State ) ? weapon.State
				: weapon.Shotgun ? "r870" : weapon.Slot == 1 ? "beretta92" : "m4";
			if ( !shield ) globals[reload] = 1;
		}

		var states = new Dictionary<string, XmlNode>( StringComparer.Ordinal );
		foreach ( var include in machine.Elements( "states" ) )
			foreach ( var state in Read( "animation_states", include.Attribute( "file" ) ).Elements( "state" ) )
				states[state.Attribute( "name" )] = state;
		var animations = new Dictionary<string, string>( StringComparer.Ordinal );
		var animationNodes = new Dictionary<string, XmlNode>( StringComparer.Ordinal );
		var masks = new Dictionary<string, IReadOnlyDictionary<string, float>>( StringComparer.Ordinal );
		var visited = new HashSet<string>( StringComparer.Ordinal );
		void Subset( XmlNode node, int depth )
		{
			if ( depth > 32 ) throw new InvalidDataException( "Animation subset nesting exceeds limit." );
			foreach ( var anim in node.Elements( "anim" ) )
				if ( anim.Attribute( "name" ) is { } name && anim.Attribute( "file" ) is { } file )
				{
					animations[name] = file;
					animationNodes[name] = anim;
				}
			foreach ( var include in node.Elements( "subset" ) )
			{
				string path = include.Attribute( "file" );
				if ( !visited.Add( path ) ) continue;
				if ( visited.Count > 128 ) throw new InvalidDataException( "Too many animation subsets." );
				Subset( Read( "animation_subset", path ), depth + 1 );
			}
		}
		foreach ( var dependency in unit.Element( "dependencies" )?.Elements( "depends_on" ) ?? [] )
			if ( dependency.Attribute( "animation_def" ) is { } path )
			{
				var document = Read( "animation_def", path );
				foreach ( var set in document.Elements( "blend_set" ) )
				{
					var bones = document.Elements( "animatable_set" ).First( a => a.Attribute( "name" ) == set.Attribute( "animatable_set" ) )
						.Elements( "bone" ).ToArray();
					var mask = bones.ToDictionary( b => b.Attribute( "name" ), _ => 0f, StringComparer.Ordinal );
					foreach ( var entry in set.Elements( "blend" ) )
						foreach ( var bone in bones )
							if ( entry.Attribute( "name" ) == bone.Attribute( "name" )
								|| (entry.Attribute( "alias" ) is { } alias && (bone.Attribute( "alias" ) ?? "").Split( ' ' ).Contains( alias )) )
								mask[bone.Attribute( "name" )] = Weight( entry.Attribute( "weight" ), globals );
					masks[set.Attribute( "name" )] = mask;
				}
				foreach ( var set in document.Elements( "animation_set" ) ) Subset( set, 0 );
			}

		string pose = shield ? "crouch" : "stand";
		var actions = npc.Civilian ? new Dictionary<string, string>
		{
			["idle"] = $"civilian/idle/group_{(npc.Female ? 5 : 4)}/blend_1",
			["walk"] = "civilian/move/walk/fwd",
			["run"] = "civilian/move/run/fwd",
			["surrender"] = "civilian/drop/tied/group1/loop"
		} : new Dictionary<string, string>
		{
			["idle"] = shield ? "std/crouch/still/idle" : "std/stand/still/idle/look",
			["walk"] = $"std/{pose}/move/walk/fwd",
			["run"] = $"std/{pose}/move/run/fwd",
			["reload"] = $"upper_body/{pose}_reload"
		};
		if ( Variable( "base", "_tweak_table" ) == "spooc" ) actions["special"] = "std/stand/still/spooc_strike";
		actions["reference"] = "civilian/idle/so_debug_tpose";
		foreach ( string gait in new[] { "walk", "run" } )
			foreach ( string direction in new[] { "bwd", "l", "r" } )
			{
				string state = actions[gait][..^3] + direction;
				if ( states.ContainsKey( state ) ) actions[$"{gait}_{direction}"] = state;
			}
		return actions.ToDictionary( a => a.Key, a =>
		{
			var selection = ResolveState( a.Value, states, animations, globals );
			string file = selection.File;
			if ( find( "animation", file ) is null ) throw new InvalidDataException( $"Missing NPC animation {npc.Id}/{a.Key}: {file}" );
			return NpcAnimationPlan.Read( selection.State, file, states, animationNodes, masks, selection.Values,
				machine.Attribute( "timebase" ) );
		} );
	}

	/// <summary>
	/// Select a deterministic metadata/browser clip without Lua callbacks.
	/// Runtime playback uses the full layers and masks from PlansForNpc.
	/// </summary>
	internal static string Resolve( string stateName, IReadOnlyDictionary<string, XmlNode> states,
		IReadOnlyDictionary<string, string> animations, IReadOnlyDictionary<string, float> globals )
		=> ResolveState( stateName, states, animations, globals ).File;

	internal static (string File, string State, Dictionary<string, float> Values) ResolveState( string stateName, IReadOnlyDictionary<string, XmlNode> states,
		IReadOnlyDictionary<string, string> animations, IReadOnlyDictionary<string, float> globals )
	{
		var visited = new HashSet<string>( StringComparer.Ordinal );
		for ( int depth = 0; depth < 32; depth++ )
		{
			if ( !visited.Add( stateName ) || !states.TryGetValue( stateName, out var state ) )
				throw new InvalidDataException( $"Missing or cyclic animation state: {stateName}" );
			var values = globals.ToDictionary( p => p.Key, p => p.Value, StringComparer.Ordinal );
			// State parameters inherit along the authored slash-delimited hierarchy.
			var prefixes = stateName.Split( '/' );
			for ( int i = 1; i <= prefixes.Length; i++ )
				if ( states.TryGetValue( string.Join( "/", prefixes.Take( i ) ), out var parent ) )
					foreach ( var param in parent.Elements( "param" ) )
						values[param.Attribute( "name" )] = Weight( param.Attribute( "value" ), values );
			var anims = state.Elements( "anim" ).Select( a => (Node: a, Weight: Weight( a.Attribute( "weight" ), values )) )
				.Where( a => a.Weight > 0 ).OrderBy( a => a.Weight ).ToArray();
			if ( anims.Length > 0 )
			{
				string name = anims[^1].Node.Attribute( "name" );
				return animations.TryGetValue( name, out var file ) ? (file, stateName, values)
					: throw new InvalidDataException( $"Missing animation alias {name} in {stateName}." );
			}
			// Only templates delegate to exits; concrete states retain zero-weight poses.
			if ( state.Elements( "anim" ).Any() ) throw new InvalidDataException( $"No active animation in {stateName}." );
			var next = state.Elements( "exit" ).Select( e => (Node: e, Weight: Weight( e.Attribute( "weight" ), values )) )
				.Where( e => e.Weight > 0 ).OrderByDescending( e => e.Weight ).FirstOrDefault();
			stateName = next.Node?.Attribute( "name" ) ?? throw new InvalidDataException( $"No animation or branch in {stateName}." );
		}
		throw new InvalidDataException( "Animation state nesting exceeds limit." );
	}

	// Parse weight arithmetic over globals/parameters; reject unknown variables and syntax.
	internal static float Weight( string expression, IReadOnlyDictionary<string, float> values )
	{
		if ( expression is null ) return 1;
		if ( expression.Length > 1024 ) throw new InvalidDataException( "Animation weight exceeds limit." );
		int at = 0;
		void Space() { while ( at < expression.Length && char.IsWhiteSpace( expression[at] ) ) at++; }
		bool Take( char c ) { Space(); if ( at >= expression.Length || expression[at] != c ) return false; at++; return true; }
		float Sum( int depth )
		{
			float value = Product( depth );
			while ( true ) { if ( Take( '+' ) ) value += Product( depth ); else if ( Take( '-' ) ) value -= Product( depth ); else return value; }
		}
		float Product( int depth )
		{
			float value = Atom( depth );
			while ( true ) { if ( Take( '*' ) ) value *= Atom( depth ); else if ( Take( '/' ) ) value /= Atom( depth ); else return value; }
		}
		float Atom( int depth )
		{
			if ( depth > 32 ) throw new InvalidDataException( "Animation weight nesting exceeds limit." );
			if ( Take( '+' ) ) return Atom( depth + 1 );
			if ( Take( '-' ) ) return -Atom( depth + 1 );
			if ( Take( '(' ) )
			{
				float value = Sum( depth + 1 );
				if ( !Take( ')' ) ) throw new InvalidDataException( "Unclosed animation weight." );
				return value;
			}
			Space();
			int start = at;
			if ( at < expression.Length && (char.IsLetter( expression[at] ) || expression[at] == '_') )
			{
				while ( at < expression.Length && (char.IsLetterOrDigit( expression[at] ) || expression[at] == '_') ) at++;
				if ( values.TryGetValue( expression[start..at], out var value ) ) return value;
				throw new InvalidDataException( $"Unknown animation weight variable: {expression[start..at]}" );
			}
			while ( at < expression.Length && (char.IsDigit( expression[at] ) || expression[at] == '.') ) at++;
			if ( float.TryParse( expression[start..at], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number ) ) return number;
			throw new InvalidDataException( $"Invalid animation weight: {expression}" );
		}
		float result = Sum( 0 );
		Space();
		if ( at != expression.Length || !float.IsFinite( result ) ) throw new InvalidDataException( $"Invalid animation weight: {expression}" );
		return result;
	}
}
