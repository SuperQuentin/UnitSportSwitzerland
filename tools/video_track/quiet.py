"""MediaPipe's library sends usage statistics to Google and offers no switch: nothing here may leave the machine."""
import ctypes
import os


def no_network():
    """Points this process's (only this one's) web requests at a port where nothing listens. Before MediaPipe is loaded."""
    dead = "127.0.0.1:9"
    if os.name != "nt":    # not tried there: only if those builds honour it
        for name in ("HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY"):
            os.environ[name] = os.environ[name.lower()] = f"http://{dead}"
        return

    class ProxyInfo(ctypes.Structure):
        _fields_ = [("access", ctypes.c_ulong), ("proxy", ctypes.c_char_p), ("bypass", ctypes.c_char_p)]

    info = ProxyInfo(3, dead.encode(), b"")                       # INTERNET_OPEN_TYPE_PROXY
    done = ctypes.windll.wininet.InternetSetOptionA(None, 38, ctypes.byref(info), ctypes.sizeof(info))    # INTERNET_OPTION_PROXY
    if not done:
        raise SystemExit("could not keep MediaPipe off the network, so it was not started")
