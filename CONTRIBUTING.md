# Contributing to YARG
If you'd like to contribute to YARG, you're in the right place! Whether you are an artist or a programmer, your addition to YARG matters.

That being said, there are guidelines you have to follow which will be outlined in this document.
**If a guideline is broken in your contribution, it may not be accepted by maintainers.**

## Organization
To stay organized, please join our Discord [here](https://discord.gg/sqpu4R552r), this will allow contributors to talk about ideas, or get help with the codebase. This is especially useful for artists, as they may not have to deal with GitHub if they are not familiar with it. It's recommended that you ask there before working on a new feature, in case someone is already working on a feature/change, or there's a reason why we haven't implemented it.

A basic todo list can be accessed [here](https://yarg.youtrack.cloud/agiles/147-7/current), which has important/major features for upcoming update(s). If you don't know what to work on, looking here is a good start! However, if you want to change or add something that isn't there, feel free to do so as well.

## General Guidelines
1. All PR's must be based on the `dev` branch. PRs based on the `master` branch will not be accepted.
2. All content/assets **MUST** be originally made, have proper licensing, or be public domain. **NO RIPPING ASSETS FROM OTHER GAMES.** **NO AI-GENERATED OR ASSISTED ASSETS.** Your PR will immediately be denied. This includes most things that are not code, such as art, 3D models, and audio.
3. If you add source code from other libraries, or just add other libraries, **please check if the licenses are compatible**. If they are not, your PR will also be denied.
4. Please do not submit PRs that involve breaking the law. Normally, this will pertain to breaking encryption or DRM, but it can also include other things. If you are unsure, please ask in the Discord server.
5. Please try to follow code styling. Most IDEs should be able to detect it from the `.editorconfig` file.
6. We **strongly** recommend you join the Discord server to discuss your changes before submitting a PR. This will help avoid duplicate work, and will also allow you to get feedback on your changes before you submit them. If you make a large change without discussing it with the maintainers first, your PR may be denied, regardless of how good it is.

## AI Coding Assistants

As with the output of any tooling, the result may be incorrect or inappropriate. You are expected to understand and to be able to defend everything you submit. If you are unable to do so, then do not submit the resulting changes.

The human submitter is responsible for:
* Reviewing all AI-generated code
* Ensuring compliance with licensing requirements
* Taking full responsibility for the contribution

Furthermore, **all** text designed for human consumption (e.g., comments, documentation, user-facing strings, commit messages, PR title and description, etc.) **must** be written by a human. AI-generated text is not allowed in these contexts. If we notice that AI-generated text has been used in these contexts, we will ask you to change it; failing that, your PR will be denied.

## Writing

PR descriptions do not need to be long and complicated! You can just write a short description in plain English of your changes at a high level, along with any abnormal design decisions you think we should be aware of, and that is good enough! You do not need 500 sub-headers for a simple change.

Same goes for code comments. You do not need to write a novel in your code comments, they should explain the "why" of your code, not the "what". If you are writing a function that adds two numbers together, you do not need to write a comment that says "This function adds two numbers together." Instead, you should explain why this function is necessary, or why it is implemented in the way it is.

## Feature Categorization
New features and additions to YARG can be organized in one of six categories, please read below to see if what you plan to add is a fit for the game. If you're confused on what category a feature may fall into, feel free to ask in the Discord server!

> **In-Development:** Features that are either in active development, or imminently planned within the next couple of stable releases. Largely thought-out and designed already, barring any surprises. **Do not submit a PR for these (without prior coordination); we're on it already!**

> **Planned:** Features that we intend to be added long-term, in a vague *someday* state. Design may already be well-formed, be "we'll figure it out when we get to it", or anywhere in-between. Examples include Pro Guitar and Leaderboards. **PRs are welcome if you want to beat us to the punch!**

> **Stretch Goal:** Features that are on our mind as a bit of a pipe dream for the distant future. Not thoroughly designed yet, and not guaranteed that it ever will be. Examples include DJ and Realtone Support. **PRs are discouraged since we want to give stretch goal features more thought, but you're welcome to experiment and share your progress! Large progress on a stretch goal may promote it to a higher tier.**

> **Eligible:** Features that we don't intend to ever implement ourselves, but which we're still open to if someone wants to take the time. Examples include Band Moments and Power Gig Guitar mode. **PRs are welcome!**

> **Problematic:** Features we don't intend to implement because they may have big, headachey impacts on the rest of the game. Not strictly forbidden, but very unlikely to work in practice. Examples include Freestyle Guitar/Vox and Vocal Phoneme Detection. **PRs are heavily discouraged, but if you can *really* pull it off, we won't rule anything out!**

> **Out of Scope:** Something we have explicitly ruled out from ever being a part of YARG. Examples include Lift notes, Hi-Hat support on 4L/Pro Drums, and CON Decryption. **Do NOT PR these features. Your PR will immediately be denied.**
