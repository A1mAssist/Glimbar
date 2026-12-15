using System.Collections.Generic;
using Glimbar.Core.Deck;
using Glimbar.Services;

namespace Glimbar.Rendering;

public record struct DeckPanelState(DeckState state, bool[][] modules, DeckPendingPhone? Pending,
	IReadOnlyList<DeckPhoneRow> phones, string? TypedCode = null, DeckLicenceState licence = DeckLicenceState.None)
{
	public DeckState State { get; set; } = state;

	public bool[][] Modules { get; set; } = modules;

	public DeckPendingPhone? Pending { get; set; } = Pending;

	public IReadOnlyList<DeckPhoneRow> Phones { get; set; } = phones;

	public string? TypedCode { get; set; } = TypedCode;

	public DeckLicenceState Licence { get; set; } = licence;

	public void Deconstruct(
		out DeckState state,
		out bool[][] modules,
		out DeckPendingPhone? pending,
		out IReadOnlyList<DeckPhoneRow> phones,
		out string? typedCode,
		out DeckLicenceState licence)
	{
		state = State;
		modules = Modules;
		pending = Pending;
		phones = Phones;
		typedCode = TypedCode;
		licence = Licence;
	}
}
