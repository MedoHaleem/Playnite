# Playnite

The game library application in this repository.

## Language

**Installed distribution**:
The Playnite program directory a person runs. Not this source tree, and not an installer package.
_Avoid_: Distribution, install folder, build output

**User data**:
State that belongs to an installed distribution and survives a deploy of program files.
_Avoid_: Library configurations, settings

**Program files**:
Binaries and shipped content a deploy may replace.
_Avoid_: The build, the app

**Add-on**:
An extension package Playnite loads from an installed distribution, whether shipped with the app or installed from the add-on browser.
_Avoid_: Plugin

**Add-on browser**:
The in-app catalog used to search, install, and update add-ons.
_Avoid_: Plugin store, extension store
