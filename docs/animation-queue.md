# Animation queue

[Back to the README](../README.md)

The **Queue** tab plays several clips one after another as one timeline, to see how they join.

## Building a queue

- Right-click a clip or a folder in the library and choose **Add to queue**.
- Drag clips or a folder from the library into the list. They are inserted where you drop them.
- **Add selected clips** adds what is selected in the library.
- Drag a row to reorder it. **Up**, **Down**, **Remove** and **Clear** do what they say.

The same clip can be queued more than once.

## Playing

**▶ Play queue** decodes the clips and plays them in order.

- Each clip plays to its end, then the next starts. **Blend (s)** is how long the two poses are mixed at the join, 0 to 2 seconds.
- Root motion carries on from clip to clip, so a walk start, a walk loop and a stop travel as one movement.
- The Annotations tab lists every clip's annotations at queue times.
- Double-click a row to jump to that clip.

The queue plays on the body of its first clip. Queue clips for one actor and one view. A third-person and a first-person clip in the same queue will not both look right.

**Open in window** moves the queue to its own window beside the viewport. Closing that window puts it back in the tab.

The queue and its blend time are saved with the session and in scenes.
