"""The mod's own category in the vehicle editor's parts list (Rhen, 2026-12-08: the parts were spread over the stock
categories and hard to find).

A KSA editor category is an <EditorTagDef>. Each tag also carries behaviour flags (may be the root part, may be
face-snapped onto, sorts by diameter, ...), and a part gets the OR of the flags of all its tags
(PartTemplate.OnDataLoad, KSA 2026.11.16). So every part gets two tags: the visible category, which has no flags,
and a hidden tag (NotaCategory) that copies the flags of the stock category the part used to be in. The parts then
behave exactly as before and are listed only under the mod's category.

Used by the gen_*.py generators, and by apply_editor_tags.py to rewrite XML that is already generated.
"""
import re

CATEGORY = "Proc Aero"  # shown in capitals in a column about 14 letters wide (Rhen, 2026-12-08)

# The stock tags' flags, copied from Content/Core/CoreEditorTagsGameData.xml (KSA 2026.11.16).
STOCK_FLAGS = {
    "Capsules":   'FaceSnapBlacklist="true" RootPartWhitelist="true" FaceSnapTargetWhitelist="true" DiameterFilterlist="true"',
    "Engines":    'FaceSnapBlacklist="true" RootPartWhitelist="true" DiameterFilterlist="true"',
    "Structural": 'RootPartWhitelist="true" FaceSnapTargetWhitelist="true" DiameterFilterlist="true"',
    "Fuel Tanks": 'RootPartWhitelist="true" FaceSnapTargetWhitelist="true" DiameterFilterlist="true"',
    "Landing":    "",
}


def hidden(stock):
    return "ProcAeroParts.As" + stock.replace(" ", "")


def refs(stock):
    """The <EditorTag> elements for a part that the stock game would file under `stock`. Hidden stays hidden."""
    if stock == "Hidden" or stock not in STOCK_FLAGS:
        return f'<EditorTag Ref="{stock}" />'
    out = f'<EditorTag Ref="{CATEGORY}" />'
    if STOCK_FLAGS[stock]:
        out += f'<EditorTag Ref="{hidden(stock)}" />'
    return out


def defs_xml():
    lines = ['<?xml version="1.0" encoding="utf-8"?>',
             '<!-- Written by tools/editor_tags.py. The mod\'s category in the editor\'s parts list, and hidden tags that',
             '     give each part the flags of the stock category it would otherwise be in. -->',
             '<Assets>',
             f'  <EditorTagDef Id="{CATEGORY}" />']
    for stock, flags in STOCK_FLAGS.items():
        if flags:
            lines.append(f'  <EditorTagDef Id="{hidden(stock)}" {flags} NotaCategory="true" />')
    lines.append('</Assets>')
    return "\n".join(lines) + "\n"


_ONE = re.compile(r'<EditorTag Ref="([^"]+)" />')


def rewrite(xml):
    """Swap every stock <EditorTag> in already generated XML for refs(). Running it twice changes nothing."""
    def block(m):
        if f'Ref="{CATEGORY}"' in m.group(2):
            return m.group(0)
        return m.group(1) + _ONE.sub(lambda t: refs(t.group(1)), m.group(2)) + m.group(3)
    return re.sub(r'(<EditorTags[^>]*>)(.*?)(</EditorTags>)', block, xml, flags=re.S)
