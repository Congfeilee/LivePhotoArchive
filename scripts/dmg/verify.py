"""Validate the mounted image actually shipped, including the Finder icon layout."""
import base64
import os
from pathlib import Path
import plistlib
import sys
from ds_store import DSStore

root = Path(sys.argv[1])
contents = root / 'LivePhotoArchive.app/Contents'
assert {p.name for p in root.iterdir() if not p.name.startswith('.')} == {'Applications', 'LivePhotoArchive.app'}
assert os.readlink(root / 'Applications') == '/Applications'
assert (contents / 'Resources/LICENSE.txt').is_file()
assert (root / '.background.tiff').is_file()
with DSStore.open(str(root / '.DS_Store'), 'r') as store:
    positions = {e.filename: e.value for e in store if e.code == b'Iloc'}
assert positions == {'LivePhotoArchive.app': (175, 196), 'Applications': (525, 196)}, positions
info = plistlib.loads((contents / 'Info.plist').read_bytes())
assert (contents / 'Resources/Sparkle-LICENSE.txt').is_file()
framework = contents / 'Frameworks/Sparkle.framework'
for tool in ['Sparkle', 'Autoupdate', 'Updater.app/Contents/MacOS/Updater']:
    assert os.access(framework / tool, os.X_OK), tool
assert len(base64.b64decode(info['SUPublicEDKey'], validate=True)) == 32
assert info['SUVerifyUpdateBeforeExtraction'] and info['SURequireSignedFeed']
assert info['SURequireFeedBundleIdentifier'] and info['SUSignedFeedFailureExpirationInterval'] == 0
assert not info['SUAllowsPackageUpdates'] and not info['SUEnableAutomaticChecks']
[exported] = info['UTExportedTypeDeclarations']
assert exported['UTTypeTagSpecification']['public.filename-extension'] == ['livepa']
[document, viewer] = info['CFBundleDocumentTypes']
uti = ['cn.local.livephotoarchive.document']
assert [exported['UTTypeIdentifier']] == document['LSItemContentTypes'] == uti
[imported] = info['UTImportedTypeDeclarations']
assert imported['UTTypeTagSpecification']['public.filename-extension'] == ['livp']
assert viewer['CFBundleTypeRole'] == 'Viewer' and viewer['LSHandlerRank'] == 'Alternate'
assert [imported['UTTypeIdentifier']] == viewer['LSItemContentTypes'] == ['cn.local.livephotoarchive.livp']
uti += viewer['LSItemContentTypes']
for name, point in [('LivePhotoPreview', 'preview'), ('LivePhotoThumbnail', 'thumbnail')]:
    plugin = plistlib.loads((contents / f'PlugIns/{name}.appex/Contents/Info.plist').read_bytes())
    assert plugin['CFBundleIdentifier'] == info['CFBundleIdentifier'] + '.' + name
    assert plugin['CFBundleVersion'] == info['CFBundleVersion']
    ext = plugin['NSExtension']
    assert ext['NSExtensionPointIdentifier'] == 'com.apple.quicklook.' + point
    assert ext['NSExtensionAttributes']['QLSupportedContentTypes'] == uti
print('PASS — Finder layout, Applications link, license, signed Sparkle updates, .livepa/.livp and both Quick Look extensions')
