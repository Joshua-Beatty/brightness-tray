#!/bin/sh
# Installs the Brightness Tray GNOME Shell extension for the current user, and the
# udev rule that lets it reach the monitors. Asks for sudo only for the udev rule.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
uuid=brightness-tray@joshua-beatty.github.com
dest="${XDG_DATA_HOME:-$HOME/.local/share}/gnome-shell/extensions/$uuid"
rule=60-brightness-tray-i2c.rules

mkdir -p "$(dirname "$dest")"
rm -rf "$dest"
cp -r "$here/$uuid" "$dest"
echo "Installed the extension to $dest"

if ! cmp -s "$here/$rule" "/etc/udev/rules.d/$rule" || [ ! -e /etc/modules-load.d/brightness-tray.conf ]; then
    echo "Installing the udev rule for monitor access (needs sudo)..."
    sudo install -m 644 "$here/$rule" "/etc/udev/rules.d/$rule"
    # /dev/i2c-N only exists while the i2c-dev module is loaded.
    echo i2c-dev | sudo tee /etc/modules-load.d/brightness-tray.conf > /dev/null
    sudo modprobe i2c-dev
    sudo udevadm control --reload
    sudo udevadm trigger --subsystem-match=i2c-dev
fi

cat <<MSG

Almost there:
  1. Log out and back in, so GNOME Shell sees the new extension.
  2. Run:  gnome-extensions enable $uuid
MSG
