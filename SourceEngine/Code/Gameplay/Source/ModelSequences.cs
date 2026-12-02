using System.Runtime.CompilerServices;
using System;

namespace Source1;

/// <summary>
/// A mounted model's sequence data, read once per model: the engine caches only the JSON, so every
/// GetData call deserializes it again. Names are deduplicated, the first sequence of a name wins.
/// </summary>
public sealed class ModelSequences
{
	static readonly ConditionalWeakTable<Model, ModelSequences> Cache = new();

	readonly Model _model;
	readonly Dictionary<(string From, string To), string> _transitions = new();
	readonly Dictionary<string, SourceModelSequenceData> _byName = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<SourceModelSequenceData>> _byActivity = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _activities = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, SourceModelSequenceData[]> _variants = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _gestures = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyList<SourceModelSequenceData> All { get; }
	public IEnumerable<SourceModelSequenceData.Event> Events => All.SelectMany( sequence => sequence.Events );

	ModelSequences( Model model )
	{
		_model = model;
		All = model.GetData<SourceModelSequenceData[]>() ?? [];
		foreach ( var sequence in All )
		{
			_byName.TryAdd( sequence.Name, sequence );
			if ( !string.IsNullOrEmpty( sequence.Activity ) )
			{
				if ( !_byActivity.TryGetValue( sequence.Activity, out var matches ) )
					_byActivity.Add( sequence.Activity, matches = [] );
				matches.Add( sequence );
			}
			if ( sequence.EntryNode is null || sequence.ExitNode is null || sequence.EntryNode == sequence.ExitNode ) continue;
			if ( sequence.TransitionGoals is null )
				_transitions.TryAdd( (sequence.EntryNode, sequence.ExitNode), sequence.Name );
			else
				foreach ( var goal in sequence.TransitionGoals )
					_transitions.TryAdd( (sequence.EntryNode, goal), sequence.Name );
		}
	}

	internal string Transition( string current, string goal ) => _transitions.GetValueOrDefault( (Get( current )?.ExitNode, Get( goal )?.EntryNode) );

	internal IEnumerable<string> TransitionsTo( IEnumerable<string> choices )
	{
		var goals = choices.Select( name => Get( name )?.EntryNode ).ToHashSet();
		return _transitions.Where( x => goals.Contains( x.Key.To ) ).Select( x => x.Value ).Distinct();
	}

	public static ModelSequences Of( Model model ) => Cache.GetValue( model, x => new ModelSequences( x ) );

	public SourceModelSequenceData Get( string name ) => name is not null && _byName.TryGetValue( name, out var sequence ) ? sequence : null;

	internal IReadOnlyList<SourceModelSequenceData> WithActivity( string activity ) =>
		activity is not null && _byActivity.TryGetValue( activity, out var sequences ) ? sequences : [];

	/// <summary>The highest weighted full-body sequence with a clip for an activity; additive gesture layers are skipped.</summary>
	public string FindActivity( string activity, string fallback = null ) => Find( _activities, activity, delta: false ) ?? fallback;

	internal string PickActivity( string activity, int seed )
	{
		if ( !_variants.TryGetValue( activity, out var variants ) )
		{
			variants = WithActivity( activity ).Where( s => !s.Delta && _model.AnimationClips().ContainsKey( s.Name ) ).ToArray();
			_variants[activity] = variants;
		}
		return variants.Length > 1 ? Pick( variants, new Random( seed ) ) : variants.FirstOrDefault()?.Name;
	}

	internal static string Pick( SourceModelSequenceData[] sequences, Random random, string current = null )
	{
		var total = 0;
		foreach ( var sequence in sequences )
		{
			if ( sequence.ActivityWeight < 0 && sequence.Name == current ) return sequence.Name;
			total += Math.Abs( sequence.ActivityWeight );
		}
		var choice = random.Next( total );
		foreach ( var sequence in sequences )
		{
			choice -= Math.Abs( sequence.ActivityWeight );
			if ( choice < 0 ) return sequence.Name;
		}
		return sequences.FirstOrDefault()?.Name;
	}

	/// <summary>
	/// The full-body or additive sequence for an activity given the entity's active activity modifiers, as CS:GO and
	/// Titanfall choose: only variants whose modifiers are all active qualify, the one matching the most wins, then weight.
	/// </summary>
	public string FindActivity( string activity, IReadOnlyCollection<string> modifiers, bool delta = false )
	{
		if ( string.IsNullOrEmpty( activity ) )
			return null;
		return WithActivity( activity ).Where( x => x.Delta == delta && _model.AnimationClips().ContainsKey( x.Name )
				&& x.ActivityModifiers.All( m => modifiers.Contains( m, StringComparer.OrdinalIgnoreCase ) ) )
			.OrderByDescending( x => x.ActivityModifiers.Length ).ThenByDescending( x => x.ActivityWeight ).FirstOrDefault()?.Name;
	}
	/// <summary>The additive delta sequence with a clip for an ACT_GESTURE_* activity.</summary>
	public string FindGesture( string activity ) => Find( _gestures, activity, delta: true );

	string Find( Dictionary<string, string> found, string activity, bool delta )
	{
		if ( string.IsNullOrEmpty( activity ) )
			return null;

		if ( found.TryGetValue( activity, out var name ) )
			return name;

		// With no modifiers active, the variants that need none come first (as CS:GO and Titanfall choose), then weight.
		SourceModelSequenceData best = null;
		if ( _byActivity.TryGetValue( activity, out var matches ) )
		{
			var clips = _model.AnimationClips();
			foreach ( var sequence in matches )
			{
				if ( sequence.Delta != delta ) continue;
				if ( best is not null )
				{
					int count = sequence.ActivityModifiers?.Length ?? 0, bestCount = best.ActivityModifiers?.Length ?? 0;
					if ( count > bestCount || count == bestCount && sequence.ActivityWeight <= best.ActivityWeight ) continue;
				}
				if ( clips.ContainsKey( sequence.Name ) ) best = sequence;
			}
		}
		name = best?.Name;
		found[activity] = name;
		return name;
	}
}
