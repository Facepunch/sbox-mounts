namespace CreationEngine.Formats;

/// <summary>
/// How the form IDs that each plugin stores, which go by its own list of masters, are made to suit a whole load order.
/// Games that share an index between several small plugins have a scheme of their own.
/// </summary>
public class FormIdScheme
{
	/// <summary>The load index of forms that belong to a plugin that isn't loaded.</summary>
	const uint MissingMaster = 0xFF;

	readonly Dictionary<string, uint> indices = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Add the next plugin in the load order. Gives back what turns the form IDs it stores into global ones.
	/// </summary>
	/// <param name="name">The plugin's file name.</param>
	/// <param name="flags">The flags of its header.</param>
	/// <param name="masters">The file names of the plugins it depends on.</param>
	public virtual Func<uint, uint> Add( string name, RecordFlags flags, IReadOnlyList<string> masters )
	{
		uint index = (uint)indices.Count;
		uint[] owners = [.. masters.Select( x => indices.TryGetValue( x, out uint master ) ? master : MissingMaster ), index];
		indices[name] = index;
		return formId => owners[Math.Min( formId >> 24, owners.Length - 1 )] << 24 | formId & 0xFFFFFF;
	}

	/// <summary>The place in the load order of the plugin that a global form ID belongs to, and the ID within it.</summary>
	public virtual (int Plugin, uint Id) Split( uint formId ) => ((int)(formId >> 24), formId & 0xFFFFFF);
}
