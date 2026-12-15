import os

app = os.path.abspath('image/LivePhotoArchive.app')
format = 'UDZO'
compression_level = 9
size = '32m'
files = [app]
symlinks = {'Applications': '/Applications'}
background = os.path.abspath('background.png')
icon = os.path.join(app, 'Contents/Resources/AppIcon.icns')
window_rect = ((160, 150), (700, 510))
icon_locations = {'LivePhotoArchive.app': (175, 196), 'Applications': (525, 196)}
icon_size = 112
text_size = 13
