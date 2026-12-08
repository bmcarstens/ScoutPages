import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CONTACT_EMAIL } from '../core/site-info';

/** The license name and official text, shown in the footer link and on the License page. */
export const LICENSE_NAME = 'PolyForm Noncommercial License 1.0.0';
export const LICENSE_URL = 'https://polyformproject.org/licenses/noncommercial/1.0.0/';

/**
 * The ScoutPages software license, linked from the footer: a plain-language summary of the PolyForm Noncommercial
 * License (what it allows, what it doesn't, no warranty), with the official text one click away. The summary isn't the
 * license; the official text decides.
 */
@Component({
  imports: [RouterLink],
  template: `
  <article class="policy">
    <div class="card lic-hero">
      <div class="lic-badge" aria-hidden="true">⚖️</div>
      <div>
        <h1 style="margin:0">Software license</h1>
        <p class="lic-name">{{ name }}</p>
        <p style="margin:.4rem 0 0">ScoutPages, the software that runs this site, is <strong>free to use and free to modify</strong>.
          Neither it nor anything made from it may be used <strong>commercially</strong>.</p>
      </div>
    </div>

    <div class="lic-grid">
      <section class="card lic-card lic-yes">
        <h2><span aria-hidden="true">✅</span> You may</h2>
        <ul>
          <li><strong>Use it</strong> to run a site for your pack, troop, crew or other group, at no cost.</li>
          <li><strong>Change it</strong>: fix it, add features, restyle it, make it your own.</li>
          <li><strong>Share it</strong>, changed or not, with others who will use it noncommercially, as long as they get the license terms too.</li>
          <li>Use it for <strong>personal</strong> projects, study, hobby and research.</li>
          <li>Use it in a <strong>charitable, educational, public safety, public research or government</strong> organization, however it's funded.
            Scouting units and the volunteer organizations around them fit here.</li>
        </ul>
      </section>

      <section class="card lic-card lic-no">
        <h2><span aria-hidden="true">🚫</span> You may not</h2>
        <ul>
          <li><strong>Sell it</strong>, or sell access to it, a hosted copy, or anything made from it.</li>
          <li>Use it to run a <strong>business</strong> or a paid service, or for any other commercial purpose.</li>
          <li><strong>Remove the license</strong> or its notices when you pass a copy on.</li>
        </ul>
        <p class="small" style="margin-bottom:0">Not sure whether your use is commercial? Ask first:
          <a [href]="'mailto:' + email">{{ email }}</a>.</p>
      </section>
    </div>

    <section class="card lic-card lic-warn">
      <h2><span aria-hidden="true">⚠️</span> No warranty</h2>
      <p style="margin-bottom:0">The software is provided <strong>as is</strong>, without any warranty or condition of any kind. Its authors and
        contributors aren't liable for any damages or losses from using it, as far as the law allows. Whoever runs a site with it is responsible
        for running it: hosting, backups, security updates and how their members' information is handled (see the
        <a routerLink="/privacy">privacy policy</a> and <a routerLink="/terms">terms of service</a>).</p>
    </section>

    <section class="card lic-card lic-more">
      <h2><span aria-hidden="true">📜</span> The fine print</h2>
      <ul>
        <li><strong>Patents:</strong> the license also covers any patents its contributors hold on the software, for the same noncommercial uses.
          Claiming that the software infringes a patent ends your patent license.</li>
        <li><strong>Breaking the rules:</strong> the first time you use it in a way the license doesn't allow, you have 32 days after being told
          to put things right; otherwise your license ends.</li>
        <li><strong>The real thing:</strong> this page is a friendly summary, not the license. The official text decides:
          <a [href]="url" target="_blank" rel="noopener license">{{ name }}</a>.</li>
      </ul>
    </section>

    <p style="margin-top:1.5rem"><a routerLink="/">← Home</a></p>
  </article>`,
  styles: [`
    .policy { max-width: 900px; margin: 0 auto; line-height: 1.55; }
    .lic-hero { display: flex; gap: 1.2rem; align-items: center; border-left: 6px solid var(--green);
      background: linear-gradient(135deg, color-mix(in srgb, var(--green) 12%, var(--card, #fff)), var(--card, #fff)); }
    .lic-badge { flex: 0 0 auto; width: 72px; height: 72px; border-radius: 50%; display: grid; place-items: center; font-size: 2.2rem;
      background: var(--green); box-shadow: 0 4px 14px rgba(0,0,0,.15); }
    .lic-name { margin: .2rem 0 0; font-weight: 700; color: var(--green); }
    .lic-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 1rem; margin-top: 1rem; }
    .lic-card { border-top: 5px solid var(--line); margin-top: 1rem; }
    .lic-grid .lic-card { margin-top: 0; }
    .lic-card h2 { margin-top: 0; display: flex; gap: .5rem; align-items: center; font-size: 1.2rem; }
    .lic-card li { margin: .35rem 0; }
    .lic-yes { border-top-color: #2e7d32; background: color-mix(in srgb, #2e7d32 7%, var(--card, #fff)); }
    .lic-yes h2 { color: #2e7d32; }
    .lic-no { border-top-color: #c62828; background: color-mix(in srgb, #c62828 6%, var(--card, #fff)); }
    .lic-no h2 { color: #c62828; }
    .lic-warn { border-top-color: #b26a00; background: color-mix(in srgb, #f0a000 10%, var(--card, #fff)); }
    .lic-warn h2 { color: #8a5300; }
    .lic-more { border-top-color: #1565c0; background: color-mix(in srgb, #1565c0 6%, var(--card, #fff)); }
    .lic-more h2 { color: #1565c0; }
  `],
})
export class LicensePage {
  name = LICENSE_NAME;
  url = LICENSE_URL;
  email = CONTACT_EMAIL;
}
