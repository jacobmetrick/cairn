"""Where Cairn Playback (the new world's) writes its check results in an sts2-envs env's solo role."""
import glob, os

# The game's ModStorage folder of CairnPlayback (cairn src/Cairn.Mods/ModFiles.cs FolderNameFor), Playback 0.12.0 on.
PLAYBACK_DATA = 'cairnplayback-8a6aec4b9f503a61'


def checks_dirs(env):
    """Playback's checks folders in ENV: its own storage under the account folder (0.12.0 on), then the folder of
    Playback before 0.12.0 (one name with backslashes, so the solomon lane's symlink of that name works on Linux)."""
    user = os.path.join(env, 'host', 'AppData', 'Roaming', 'SlayTheSpire2')
    own = sorted(glob.glob(os.path.join(user, 'default', '*', 'mod_data', PLAYBACK_DATA, 'data', 'checks')))
    return own + [os.path.join(env, r'host\AppData\Roaming\SlayTheSpire2\cairn-playback\checks')]


def check_files(env, pattern):
    return [f for d in checks_dirs(env) for f in glob.glob(os.path.join(d, pattern))]
