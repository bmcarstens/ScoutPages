import { Component, computed, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { UnitService } from '../core/unit';
import { Auth } from '../core/auth';
import { LookupService, groupPositions } from '../core/lookups';
import { BrandingService } from '../core/branding';
import { HealthAccess } from '../shared/health-access';
import { IconSelect, iconOptions } from '../shared/icon-select';
import { MfaSettings } from '../shared/mfa-settings';
import { EmailPreferences } from '../shared/email-preferences';
import { Roles, UserType, entries, genderOptions, needsGender, relationshipLabels, userTypeLabels, userTypeOptions } from '../core/enums';
import { ProviderLogo } from '../shared/provider-logo';
import { DeleteAccount } from '../shared/delete-account';
import { AddPassword } from '../shared/add-password';
import { TimeZoneSelect } from '../shared/time-zone-select';
import { ChatButton } from '../shared/chat-button';
import { ReauthForm } from '../shared/reauth-form';
import { ReauthTicket } from '../shared/reauth-ticket';

/** The sign-in method being linked while a social confirmation (which leaves the page) is under way. */
const LINK_PENDING_KEY = 'sp.link.pending';

@Component({
  imports: [TimeZoneSelect, ProviderLogo, DeleteAccount, AddPassword, ReauthForm, FormsModule, DatePipe, RouterLink, IconSelect, MfaSettings, EmailPreferences, ChatButton],
  template: `
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  @if (u(); as u) {
    <div class="between">
      <div style="display:flex;gap:1rem;align-items:center">
        @if (photo()) { <img [src]="photo()" class="avatar" style="width:64px;height:64px" alt=""> }
        @else if (u.positionIconUrl) { <img [src]="u.positionIconUrl" class="avatar position-avatar" style="width:64px;height:64px" alt="" title="No photo: their highest position's icon"> }
        <div><h1 class="title-row" style="margin:0">{{ u.displayName }} @if (!u.isActive) { <span class="badges"><span class="badge red">Inactive</span></span> }
          @if (u.isContactOnly) { <span class="badges"><span class="badge amber" title="Added as someone's emergency contact; hasn't claimed an account">Emergency contact only</span></span> }</h1><div class="muted">{{ types[u.userType] }}
          @if (u.userType === UT.Scout && u.age != null) { · age {{ u.age }} }
          @if (u.rank) { · @if (u.rankIconUrl) { <img class="patch" [src]="u.rankIconUrl" alt=""> }{{ u.rank }} }
          @if (u.unit) { · @if (u.unitIconUrl) { <img class="patch" [src]="u.unitIconUrl" alt=""> }{{ u.unit }} }
          </div>
          @if (u.positions.length || u.awards?.length) {
            <div class="badges profile-patches" style="justify-content:flex-start;margin-top:.4rem">
              @for (x of u.positions; track x.id) { <span class="badge green" title="Position">@if (x.iconUrl) { <img class="patch" [src]="x.iconUrl" alt=""> }{{ x.title }}</span> }
              @for (w of u.awards ?? []; track w.id) {
                <span class="badge amber" [title]="'Award' + (w.dateEarned ? ', earned ' + (w.dateEarned | date: 'mediumDate') : '')">@if (w.iconUrl) { <img class="patch" [src]="w.iconUrl" alt=""> } @else { 🏅 }{{ w.title }}</span>
              }
            </div>
          }
        </div>
      </div>
      @if (u.isActive && u.isApproved && !u.isContactOnly) { <app-chat-button [userId]="u.id" [userType]="u.userType" /> }
      @if (canEmulate()) { <button class="small secondary" (click)="emulate()">Emulate</button> }
      @if (u.canEdit) {
        <label class="btn secondary small">{{ u.photoDocumentId ? 'Change photo' : 'Add photo' }}<input type="file" accept=".jpg,.jpeg,.png,.gif,.webp" hidden (change)="uploadPhoto($any($event.target).files[0]); $any($event.target).value = ''"></label>
        @if (u.photoDocumentId) { <button class="small secondary" (click)="removePhoto()">Remove photo</button> }
      }
    </div>

    <div class="tabs" role="tablist" style="margin-top:1rem">
      @for (t of tabs(); track t.key) {
        <button type="button" role="tab" [class.active]="tab() === t.key" [attr.aria-selected]="tab() === t.key" (click)="setTab(t.key)">{{ t.label }}</button>
      }
    </div>

    @switch (tab()) {
      @case ('health') {
        <div class="grid">
          <div class="card">
            <h2 style="margin-top:0">Health form</h2>
            <p class="small muted">Protected health information. Only Health Officers, {{ isSelf() ? 'you' : 'this member' }}{{ u.userType === 1 ? ' and their guardians' : '' }} can open it.</p>
            <div>Form: {{ u.healthFormTitle || 'none on file' }}</div>
            <div>Completed: {{ (u.healthDocumentDate | date: 'mediumDate') || '—' }}</div>
            @if (brand.healthUploadsEnabled() || u.hasHealthForm) { <div>File: {{ u.hasHealthForm ? 'on file' : 'none uploaded' }}</div> }
            @if (blankForms().length) {
              <div class="small" style="margin-top:.4rem">Blank {{ blankForms().length === 1 ? 'form' : 'forms' }}:
                @for (f of blankForms(); track f.url; let last = $last) { <a [href]="f.url" target="_blank" rel="noopener">{{ f.title }}</a>{{ last ? '' : ' · ' }} }</div>
            }
            <div class="actions" style="margin-top:.4rem">
              @if (u.canViewHealth) { <button class="small secondary" (click)="health.open('/api/users/' + u.id + '/health-document', 'view', u.displayName + ': health form')">Open health form</button> }
              @if (u.hasHealthForm && u.canUploadHealth) { <button class="small danger" (click)="removeDlg.showModal()">Remove health form</button> }
            </div>
            <dialog #removeDlg class="card" style="max-width:520px;width:95vw;padding:1rem">
              <h2 style="margin-top:0">Remove health form?</h2>
              <p>This deletes the health form stored for <strong>{{ u.displayName }}</strong>, including earlier versions it replaced. It can't be undone.</p>
              <p class="warn small">Without a form on file, a physical (paper) copy may need to be given to the unit's leadership before taking part in
                some activities, such as campouts and high-adventure trips.</p>
              <p class="small muted">The form type and date completed stay on the profile; change or clear them above.</p>
              <div class="actions">
                <button type="button" class="danger" (click)="removeDlg.close(); removeHealth()">Remove health form</button>
                <button type="button" class="secondary" (click)="removeDlg.close()">Cancel</button>
              </div>
            </dialog>
            @if (u.canUploadHealth) {
              @if (healthForms().length) {
                <label style="margin-top:.6rem">Form <select [(ngModel)]="h.typeId"><option [ngValue]="null">Choose…</option>
                  @for (f of healthForms(); track f.id) { <option [ngValue]="f.id">{{ f.title }}</option> }</select></label>
              }
              <label>Date completed <input type="date" [(ngModel)]="h.completedOn"></label>
              <button class="secondary" (click)="saveHealthDate()" [disabled]="!healthReady()" title="Saves the form and date without uploading a file">Save</button>
              @if (brand.healthUploadsEnabled()) {
                <label style="margin-top:.8rem">File <input type="file" accept=".pdf,.jpg,.jpeg,.png,.gif,.webp" (change)="h.file = $any($event.target).files[0]"></label>
                <button (click)="healthAuthorized = false; healthDlg.showModal()" [disabled]="!h.file || !healthReady()">Upload health form</button>
                <!-- Before a health form is stored, the uploader authorizes keeping it electronically (the server requires it too). -->
                <dialog #healthDlg class="card" style="max-width:560px;width:95vw;padding:1rem">
                  <h2 style="margin-top:0">Authorize electronic storage</h2>
                  <p>You're uploading a health and medical form for <strong>{{ u.displayName }}</strong>. It contains private medical information.</p>
                  <p>By continuing, you confirm that you are this member, their parent or legal guardian, or a leader the member or their family has asked to
                    upload it, and you <strong>authorize this website to store the form electronically</strong>.</p>
                  <ul class="small">
                    <li>Only the member, their guardians, the unit's Health Officer and the Health Officer of an event they attend can open it. Every opening
                      is recorded.</li>
                    <li>It replaces the form on file, and it can be replaced at any time. To have it removed, ask the unit's leaders.</li>
                    <li>Your authorization, with your name and the time, is recorded in the unit's audit log.</li>
                  </ul>
                  <p class="small"><a routerLink="/privacy" target="_blank">Privacy policy</a></p>
                  <label class="check"><input type="checkbox" [(ngModel)]="healthAuthorized">I authorize the electronic storage of this health form.</label>
                  <div class="actions" style="margin-top:.8rem">
                    <button type="button" [disabled]="!healthAuthorized" (click)="healthDlg.close(); uploadHealth()">Authorize and upload</button>
                    <button type="button" class="secondary" (click)="healthDlg.close()">Cancel</button>
                  </div>
                </dialog>
              } @else {
                <p class="small muted" style="margin-top:.6rem">This unit doesn't collect health form files. Give the completed form to the unit's leaders.</p>
              }
            }
          </div>

          @if (brand.healthUploadsEnabled() || u.hasInsuranceCard) {
            <div class="card">
              <h2 style="margin-top:0">Insurance card</h2>
              <p class="small muted">Stored encrypted, under the same rules as the health form: only Health Officers, {{ isSelf() ? 'you' : 'this member' }}{{ u.userType === 1 ? ' and their guardians' : '' }} can open it.</p>
              <div>File: {{ u.hasInsuranceCard ? 'on file' : 'none uploaded' }}</div>
              <div class="actions" style="margin-top:.4rem">
                @if (u.canViewInsurance) { <button class="small secondary" (click)="health.open('/api/users/' + u.id + '/insurance-card', 'view', u.displayName + ': insurance card')">Open insurance card</button> }
                @if (u.hasInsuranceCard && u.canUploadHealth) { <button class="small danger" (click)="removeInsurance()">Remove insurance card</button> }
              </div>
              @if (u.canUploadHealth && brand.healthUploadsEnabled()) {
                <label style="margin-top:.6rem">File (front and back, as one PDF or photo if you can)
                  <input type="file" accept=".pdf,.jpg,.jpeg,.png,.gif,.webp" (change)="insFile = $any($event.target).files[0]"></label>
                <button (click)="insAuthorized = false; insDlg.showModal()" [disabled]="!insFile">{{ u.hasInsuranceCard ? 'Replace' : 'Upload' }} insurance card</button>
                <dialog #insDlg class="card" style="max-width:560px;width:95vw;padding:1rem">
                  <h2 style="margin-top:0">Authorize electronic storage</h2>
                  <p>You're uploading a health insurance card for <strong>{{ u.displayName }}</strong>. It contains private information.</p>
                  <p>By continuing, you confirm that you are this member, their parent or legal guardian, or a leader the member or their family has asked to
                    upload it, and you <strong>authorize this website to store the card electronically</strong> (encrypted).</p>
                  <ul class="small">
                    <li>Only the member, their guardians, the unit's Health Officer and the Health Officer of an event they attend can open it. Every opening
                      is recorded.</li>
                    <li>It replaces the card on file, and it can be replaced or removed at any time.</li>
                    <li>Your authorization, with your name and the time, is recorded in the unit's audit log.</li>
                  </ul>
                  <label class="check"><input type="checkbox" [(ngModel)]="insAuthorized">I authorize the electronic storage of this insurance card.</label>
                  <div class="actions" style="margin-top:.8rem">
                    <button type="button" [disabled]="!insAuthorized" (click)="insDlg.close(); uploadInsurance()">Authorize and upload</button>
                    <button type="button" class="secondary" (click)="insDlg.close()">Cancel</button>
                  </div>
                </dialog>
              }
            </div>
          }

          <!-- Allergies: only the member and Health Officers (and an event's Health Officer) see them; hidden, the card isn't shown. -->
          @if (!u.allergiesHidden) {
            <div class="card">
              <h2 style="margin-top:0">Allergies</h2>
              @if (u.canEditAllergies) {
                <label>Allergies (optional) <textarea [(ngModel)]="allergies" maxlength="1000" style="min-height:60px" placeholder="Food, medication, insect stings… and the reaction"></textarea></label>
                <button class="secondary" (click)="saveAllergies()" [disabled]="allergies.trim() === (u.allergies ?? '')">Save allergies</button>
              } @else { <div style="white-space:pre-wrap">{{ u.allergies || 'None recorded.' }}</div> }
              <p class="small muted">Only the member and Health Officers (including an event's Health Officer, for its attendees) can see these.</p>
            </div>
          }
          <div class="card">
            <h2 style="margin-top:0">Swim classification</h2>
            @if (u.canEditSwim) {
              <div class="row">
                <label>Classification <select [(ngModel)]="sw.swimClassificationId"><option [ngValue]="null">None</option>
                  @for (r of lookups.data().swimClassifications; track r.id) { <option [ngValue]="r.id">{{ r.title }}</option> }</select></label>
                <label>Test date <input type="date" [(ngModel)]="sw.swimClassificationDate" [disabled]="!sw.swimClassificationId"></label>
              </div>
              <button (click)="saveSwim()" [disabled]="!!sw.swimClassificationId && !sw.swimClassificationDate">Save swim test</button>
            } @else {
              <div>{{ u.swimClassification || 'Not tested' }} @if (u.swimClassificationDate) { <span class="muted small">· tested {{ u.swimClassificationDate | date: 'mediumDate' }}</span> }</div>
              <p class="small muted">Recorded by the unit's Health Officer or a User Manager.</p>
            }
          </div>
        </div>
      }
      @case ('security') {
        <div class="grid">
          @if (isSelf() && (providers().length || auth.me()?.logins?.length)) {
            <div class="card">
              <h2 style="margin-top:0">Sign-in methods</h2>
              <p class="small muted">Link Google, Microsoft, Apple or Facebook to sign in to this account with it, as well as
                {{ auth.me()?.hasPassword ? 'your email and password' : 'the methods below' }}.</p>
              <div class="between admin-row"><span>Email and password</span>
                <span class="badge" [class.green]="auth.me()?.hasPassword">{{ auth.me()?.hasPassword ? 'Set' : 'Not set' }}</span></div>
              @for (pr of signInProviders(); track pr) {
                <div class="between admin-row"><span class="title-row"><app-provider-logo [provider]="pr" />{{ pr }}</span>
                  @if (isLinked(pr)) {
                    <span class="actions"><span class="badge green">Linked</span>
                      <button class="small secondary" [disabled]="!!auth.me()?.emulatedBy" (click)="unlink(pr)">Unlink</button></span>
                  } @else {
                    <button class="small" [disabled]="!!auth.me()?.emulatedBy || !providers().includes(pr)" (click)="link(pr)">Link {{ pr }}</button>
                  }
                </div>
              }
              @if (linkingTo(); as pr) {
                <div style="margin-top:.6rem">
                  @if (reauth.notice()) { <div class="warn small">{{ reauth.notice() }}</div> }
                  @if (!reauth.confirmed()) {
                    <p style="margin-bottom:.3rem"><strong>Confirm it's you</strong> to link {{ pr }}: it will sign in to this account without a password or code.</p>
                    <app-reauth-form emulatingText="Sign-in methods can't be changed while emulating." (leaving)="rememberLink()" />
                  } @else {
                    <p class="small ok" style="margin:.2rem 0 .5rem">✔ Identity confirmed.</p>
                    <button (click)="link(pr)">Continue to {{ pr }}</button>
                  }
                  <div class="actions" style="margin-top:.5rem"><button class="secondary" (click)="linkingTo.set(null)">Cancel</button></div>
                </div>
              }
              @if (auth.me()?.emulatedBy) { <p class="small muted">Sign-in methods can't be changed while emulating.</p> }
            </div>
          }
          @if (isSelf() && auth.me()?.passwordSignIn) { <app-add-password /> }
          @if (isSelf()) {
            <div class="card">
              <h2 style="margin-top:0">Signed-in devices</h2>
              <p class="small muted">Signed in on a shared or lost device? Sign out everywhere: every browser and phone signed in to your account is
                signed out, including this one.</p>
              <button class="secondary" [disabled]="!!auth.me()?.emulatedBy" (click)="logoutEverywhere()">Sign out everywhere</button>
            </div>
          }
          @if (isSelf()) { <app-mfa-settings /> }
          @if (isSelf()) { <app-delete-account /> }
          @if (isUm() && !isSelf() && u.lockedUntil) {
            <div class="card">
              <h2 style="margin-top:0">Account locked</h2>
              <p class="small">Locked after too many wrong passwords or codes, until {{ u.lockedUntil | date: 'short' }}. Unlock it so they can try
                again now (only if you're sure it's them having trouble, not someone guessing).</p>
              <button class="small" [disabled]="!!auth.me()?.emulatedBy" (click)="unlock()">Unlock account</button>
            </div>
          }
          @if (isUm() && !isSelf() && u.mfaEnabled) {
            <div class="card">
              <h2 style="margin-top:0">Two-step verification</h2>
              <p class="small">On for this member. If they lost their phone and recovery codes, turn it off so they can sign in with their password and
                set it up again. They'll be emailed.</p>
              <button class="small danger" (click)="resetMfa()">Turn off two-step verification</button>
            </div>
          }
        </div>
      }
      @case ('permissions') {
        <div class="grid">
          @if (isUm()) {
              <div class="card">
                <h2 style="margin-top:0">Member type</h2>
                <div class="row">
                  <label>Member type <select [(ngModel)]="a.userType">@for (o of typeOpts; track o.value) { <option [ngValue]="o.value">{{ o.label }}</option> }</select></label>
                  <label>Email <input [(ngModel)]="a.email"></label>
                </div>
                @if (a.userType === UT.Scout) {
                  <div class="row">
                    <label>Rank <app-icon-select [(ngModel)]="a.rankId" [options]="rankOptions()" ariaLabel="Rank" /></label>
                  </div>
                } @else { <p class="small muted">Rank only applies to youth.</p> }
                <button (click)="saveAdmin()">Save</button>
              </div>
              <div class="card">
                <h2 style="margin-top:0">Account status</h2>
                <p class="small">@if (u.isActive) { Active. } @else { Deactivated: they can't sign in and are left out of lists and channels. }
                  @if (!u.isApproved) { Waiting for approval. }</p>
                <div class="actions">
                  @if (!isSelf()) {
                    @if (u.isActive) { <button class="small secondary" (click)="setActive(false)">Deactivate</button> }
                    @else { <button class="small" (click)="setActive(true)">Reactivate</button> }
                    <button class="danger small" (click)="deleteUser()">Remove member</button>
                  }
                </div>
              </div>
          }
          @if (isUm() || isSm()) {
            <div class="card">
              <h2 style="margin-top:0">Roles</h2>
              @for (r of roleOptions(); track r.id) {
                <label class="check"><input type="checkbox" [checked]="roleIds.includes(r.id)" [disabled]="!canChangeRole(r)" (change)="toggle(roleIds, r.id)">{{ r.title }}
                  @if (!appliesTo(r, u.userType)) { <span class="muted small">(not for {{ types[u.userType] }}s)</span> }</label>
              }
              <p class="small muted">Only roles for {{ types[u.userType] }}s are listed.{{ isSm() ? '' : ' Only a System Manager can grant or remove System Manager.' }}</p>
              <button class="small" (click)="saveRoles()">Save roles</button>
            </div>
          }
          @if (isUm()) {
              <div class="card">
                <h2 style="margin-top:0">Positions</h2>
                @for (g of positionGroups(u.userType); track g.userType) {
                  <h3 class="group-heading">{{ g.label }}</h3>
                  @for (x of g.items; track x.id) {
                    <label class="check"><input type="checkbox" [checked]="positionIds.includes(x.id)" (change)="toggle(positionIds, x.id)">@if (x.iconUrl) { <img class="patch" [src]="x.iconUrl" alt=""> }{{ x.title }}</label>
                  }
                } @empty { <p class="muted small">No positions set up yet (Admin → Groups &amp; positions).</p> }
                <button class="small" (click)="savePositions()">Save positions</button>
              </div>
          }
        </div>
      }
      @default {
        <div class="grid">
          <div class="card">
            <h2 style="margin-top:0">Profile</h2>
            @if (u.canEdit) {
              <label>Display name <input [(ngModel)]="p.displayName"></label>
              <div class="row"><label>Phone <input [(ngModel)]="p.phone"></label><label>Time zone <app-time-zone-select [(value)]="p.timeZone" blankLabel="Not set (the unit's time zone)" /></label></div>
              <div class="row"><label>Date of birth <input type="date" [(ngModel)]="p.dateOfBirth"></label>
                <label>Gender {{ needsGender(u.userType) ? '*' : '' }} <select [(ngModel)]="p.gender"><option value="">—</option>@for (g of genders; track g) { <option [value]="g">{{ g }}</option> }</select></label></div>
              @if (u.userType === UT.Scout) { <p class="small muted" style="margin-top:0">A youth member's email and phone are only used for system notifications; other members don't have access to them. All communication with youth happens through two-deep leadership chats.</p> }
              <p class="small muted" style="margin-top:0">Gender and a youth member's phone are only used for youth safety protocols, and only the Youth Protection Officer (and User Managers, who keep member records) can see them, to ensure proper leadership coverage and youth grouping during events.</p>
              <label>{{ lookups.groupWord() }} <app-icon-select [(ngModel)]="p.unitId" [options]="unitOptions()" [ariaLabel]="lookups.groupWord()" /></label>
              <!-- Address: only the member and User Managers see it (hidden, the server keeps what's stored). -->
              @if (!u.addressHidden) { <label>Address <textarea [(ngModel)]="p.address" style="min-height:60px"></textarea></label> }
              <label>{{ brand.memberIdLabel() }} (optional) <input [(ngModel)]="p.scoutAccountId" maxlength="50" [disabled]="!!u.scoutAccountId && !isUm()"
                [title]="u.scoutAccountId && !isUm() ? 'Only a User Manager changes it once set' : ''"></label>
              <button (click)="saveProfile()">Save profile</button>
            } @else {
              @if (u.contactHidden) {
                <p class="small muted">Youth protection: a youth member's email, phone and birthday are only shown to User Managers and Youth Protection Officers.</p>
              } @else {
                @if (u.email) { <div>Email: {{ u.email }}</div> }
                @if (u.phone) { <div>Phone: {{ u.phone }}</div> }
              }
              @if (u.address && !u.addressHidden) { <div>Address: {{ u.address }}</div> }
              @if (u.scoutAccountId) { <div>{{ brand.memberIdLabel() }}: {{ u.scoutAccountId }}</div> }
              @if (u.dateOfBirth) { <div>DOB: {{ u.dateOfBirth | date: 'mediumDate' }}</div> }
              @else if (u.age != null) { <div>Age: {{ u.age }}</div> }
            }
            <div style="margin-top:.6rem" class="small muted">@if (u.email) { Email: {{ u.email }}@if (u.emailConfirmed === false) { (not confirmed yet)} · }Swim: {{ u.swimClassification || '—' }} {{ u.swimClassificationDate ? '(' + (u.swimClassificationDate | date: 'shortDate') + ')' : '' }}</div>
            @if (u.roles.length) { <div class="small">Roles: {{ names(u.roles) }}</div> }
            @if (u.positions.length) { <div class="small">Positions: {{ names(u.positions) }}</div> }
          </div>
          @if (u.canEdit && !u.isContactOnly) {
            <div class="card">
              <h2 style="margin-top:0">Username and email</h2>
              <label>Username <input [(ngModel)]="acct.userName" maxlength="256" autocomplete="username" autocapitalize="none" spellcheck="false"></label>
              <p class="small muted" style="margin-top:0">{{ isSelf() ? 'What you sign in with' : 'What they sign in with' }} (with a password). Letters, numbers, dots,
                dashes and underscores, or an email address; it must be different from everyone else's here.</p>
              <label>Email {{ u.userType === UT.Scout ? '(optional for youth)' : '' }} <input type="email" [(ngModel)]="acct.email" autocomplete="email"></label>
              @if (u.email) {
                <p class="small" style="margin-top:0">@if (u.emailConfirmed) { <span class="badge green">Confirmed</span> }
                  @else { <span class="badge amber">Not confirmed</span> No email notifications go to it until the link we sent is opened.
                    @if (isSelf()) { <a href="" (click)="$event.preventDefault(); resendConfirmation()">Send the link again</a> }
                    @if (isUm() && !auth.me()?.emulatedBy) { <button class="small secondary" (click)="markEmailConfirmed()">Mark as confirmed</button> } }</p>
              }
              <p class="small muted" style="margin-top:0">A new email must be confirmed from the link we send to it; notifications stop until then.</p>
              <button (click)="saveAccount()" [disabled]="acct.userName.trim() === (u.userName ?? '') && acct.email.trim() === (u.email ?? '')">Save</button>
            </div>
          }
          @if (u.ypt; as y) {
            <div class="card">
              <h2 style="margin-top:0">Youth Protection Training</h2>
              <div><span class="badge" [class.green]="y.status === 'current'" [class.amber]="y.status === 'expiring'" [class.red]="y.status === 'expired'">{{ yptLabel(y.status) }}</span>
                @if (y.expiresOn) { <span class="small"> {{ y.status === 'expired' ? 'Expired' : 'Expires' }} {{ y.expiresOn | date: 'mediumDate' }}</span> }</div>
              @if (y.lapsed) {
                <p class="warn small">{{ isSelf() ? 'Your' : 'Their' }} training has lapsed, so {{ isSelf() ? 'you have' : 'they have' }} only a Unit Adult's access (no leader roles, and not counted toward two-deep leadership) until it's renewed.</p>
              }
              @if (u.canEditYpt) {
                <div class="row"><label>Expires on <input type="date" [(ngModel)]="yptExpiresOn"></label></div>
                <button (click)="saveYpt()" [disabled]="(yptExpiresOn || null) === (y.expiresOn ?? null)">Save</button>
                @if (y.expiresOn) { <button class="secondary" (click)="yptExpiresOn = ''; saveYpt()">Clear</button> }
              }
              @if (y.source) { <p class="small muted">From {{ y.source }}@if (y.updatedAt) { , {{ y.updatedAt | date: 'mediumDate' }}}.</p> }
              <p class="small muted">Kept by the Youth Protection Officer, or synced from Scoutbook. A registered leader whose training has lapsed has a Unit Adult's access only.</p>
            </div>
          }
          <div class="card">
            <h2 style="margin-top:0">Family & contacts</h2>
            @if (guardianView()) { <div class="ok small">You're updating {{ u.displayName }}'s profile as their guardian.</div> }
            @if (u.guardians.length) { <div class="title-row"><strong>Guardians:</strong> <span class="badges">@for (g of u.guardians; track g.id) { <span class="badge" [class.green]="g.userId === u.primaryContactUserId">@if (g.userId === u.primaryContactUserId) { <span title="Primary emergency contact">★</span> }<a [routerLink]="['/members', g.userId]">{{ g.name }}</a> @if (isUm()) { <a href="" (click)="$event.preventDefault(); removeRel(g.id)">×</a> }</span> }</span></div> }
            @if (u.scouts.length) { <div class="title-row"><strong>Youth:</strong> <span class="badges">@for (s of u.scouts; track s.id) { <span class="badge"><a [routerLink]="['/members', s.userId]">{{ s.name }}</a></span> }</span></div> }
            <div><strong>Emergency contacts:</strong>
              @for (c of u.emergencyContacts; track c.id) {
                <div>@if (c.userId === u.primaryContactUserId) { <span class="badge green">★ Primary</span> }{{ c.name }}@if (c.phone) { · {{ c.phone }} }@if (c.email) { · {{ c.email }} }
                  @if (c.isContactOnly) { <span class="badge" title="Not a member here. With an email, they were invited to claim an account.">not a member</span> }
                  @if (u.canEdit) { <a href="" (click)="$event.preventDefault(); removeRel(c.id)">remove</a> }</div>
              }
              @empty { <span class="muted">none</span> }
            </div>
            @if (u.canEdit && (u.guardians.length || u.emergencyContacts.length)) {
              <label style="margin-top:.5rem">Primary emergency contact
                <select [ngModel]="u.primaryContactUserId ?? null" (ngModelChange)="setPrimary($event)">
                  <option [ngValue]="null">Not chosen (first emergency contact, else a guardian)</option>
                  @for (x of contactChoices(u); track x.userId) { <option [ngValue]="x.userId">{{ x.name }} ({{ x.kind }})</option> }
                </select></label>
              <p class="small muted" style="margin-top:0">Used by default on RSVPs and listed first on event rosters.</p>
            }
            @if (isSelf() && u.scouts.length) {
              <div style="margin-top:.5rem"><strong>Your youth:</strong> you can update their profiles.
                <div class="actions" style="margin-top:.3rem">@for (s of u.scouts; track s.id) {
                  <a class="btn secondary small" [routerLink]="['/members', s.userId]">Update {{ s.name }}'s profile</a> }</div></div>
            }
            @if (u.emergencyContactFor.length) {
              <div class="title-row"><strong>Emergency contact for:</strong>
                <span class="badges">@for (x of u.emergencyContactFor; track x.id) {
                  <span class="badge"><a [routerLink]="['/members', x.userId]">{{ x.name }}</a>
                    @if (isSelf()) { <a href="" title="Stop being their emergency contact" (click)="$event.preventDefault(); stopBeingContact(x)">×</a> }</span>
                }</span>
              </div>
            }
            @for (r of u.pendingOutgoing; track r.id) {
              <div class="small muted">Waiting for {{ r.name }} to confirm being {{ r.type === 1 ? 'a guardian' : 'an emergency contact' }}.
                <a href="" (click)="$event.preventDefault(); removeRel(r.id)">withdraw</a></div>
            }
            @for (r of u.pendingIncoming; track r.id) {
              <div class="warn small between">
                <span>{{ r.name }} would like {{ isSelf() ? 'you' : u.displayName }} as {{ r.type === 1 ? 'their guardian' : 'their emergency contact' }}.</span>
                @if (r.canRespond) { <span class="actions"><button class="small" (click)="answer(r.id, true)">Confirm</button><button class="small secondary" (click)="answer(r.id, false)">Decline</button></span> }
              </div>
            }
            @if ((u.canEdit || isUm()) && auth.approved()) {
              <div class="row" style="margin-top:.6rem">
                <label>Person <select [(ngModel)]="rel.relatedUserId"><option [ngValue]="null">—</option>
                  @for (x of lookups.directory(); track x.id) { @if (x.id !== u.id) { <option [ngValue]="x.id">{{ x.displayName }}</option> } }</select></label>
                <label>As <select [(ngModel)]="rel.type">
                  <option [ngValue]="2">Emergency contact</option>
                  @if (isUm() && u.userType === 1) { <option [ngValue]="1">Guardian</option> }
                </select></label>
                <button style="flex:0 0 auto" (click)="addRel()" [disabled]="!rel.relatedUserId">Add</button>
              </div>
              <p class="small muted">{{ isUm() ? 'Links you add as a User Manager count straight away; the person named is told by email.'
                : 'The person you add gets a request and must confirm it before the link counts. Guardian links are added by a User Manager.' }}</p>
            }
            @if (u.canEdit && auth.approved() && !u.isContactOnly) {
              <details style="margin-top:.6rem">
                <summary class="small">Add an emergency contact who isn't a member here</summary>
                <label>Name * <input [(ngModel)]="ec.displayName" maxlength="200"></label>
                <div class="row">
                  <label>Email <input type="email" [(ngModel)]="ec.email" autocomplete="off"></label>
                  <label>Phone <input type="tel" [(ngModel)]="ec.phone" maxlength="50" autocomplete="off"></label>
                </div>
                <p class="small muted" style="margin-top:0">An email, a phone number, or both. With an email, they're invited to claim an account here (they don't have
                  to). If they're already a member, they're asked to confirm instead.</p>
                <button class="small" (click)="addContact()" [disabled]="!ec.displayName.trim() || (!ec.email.trim() && !ec.phone.trim())">Add emergency contact</button>
              </details>
            }
          </div>
          @if (isUm() || u.awards?.length) {
            <div class="card">
              <h2 style="margin-top:0">Awards</h2>
              @for (w of u.awards ?? []; track w.id) {
                <div class="between" style="border-bottom:1px solid var(--line);padding:.25rem 0">
                  <span>@if (w.iconUrl) { <img class="patch lg" [src]="w.iconUrl" alt=""> } @else { 🏅 } <strong>{{ w.title }}</strong> @if (w.dateEarned) { <span class="muted small">{{ w.dateEarned | date: 'mediumDate' }}</span> }
                    @if (w.notes) { <div class="small muted">{{ w.notes }}</div> }</span>
                  @if (isUm()) { <button class="small secondary" (click)="removeAward(w)">Remove</button> }
                </div>
              } @empty { <p class="muted small">No awards yet.</p> }
              @if (isUm()) {
                <div class="row" style="margin-top:.6rem">
                  <label>Award <app-icon-select [(ngModel)]="aw.awardId" [options]="awardOptions()" ariaLabel="Award" /></label>
                  <label>Date earned <input type="date" [(ngModel)]="aw.dateEarned"></label>
                </div>
                <label>Note (optional) <input [(ngModel)]="aw.notes" maxlength="500"></label>
                <button class="small" (click)="addAward()" [disabled]="!aw.awardId">Add award</button>
              }
            </div>
          }
          @if (isSelf()) { <app-email-preferences /> }
        </div>
      }
    }
  }`,
})
export class MemberDetailPage {
  api = inject(Api);
  auth = inject(Auth);
  lookups = inject(LookupService);
  id = input<string>();
  /** After linking a social login (the sign-in comes back to /profile?linked=Google or ?linkError=…). */
  linked = input<string>();
  linkError = input<string>();
  /** The tab to open (?tab=health, security or permissions); the profile tab otherwise. */
  tabParam = input<string>(undefined, { alias: 'tab' });
  brand = inject(BrandingService);
  health = inject(HealthAccess);
  readonly tab = signal('profile');
  /** Profile for everyone; Security on your own page (or a User Manager's when two-step verification can be reset); Permissions for managers. */
  tabs = computed(() => {
    const u = this.u();
    const list = [{ key: 'profile', label: 'Profile' }, { key: 'health', label: 'Health & safety' }];
    if (u && (this.isSelf() || (this.isUm() && (u.mfaEnabled || u.lockedUntil)))) list.push({ key: 'security', label: 'Security' });
    if (u && (this.isUm() || this.isSm())) list.push({ key: 'permissions', label: 'Permissions' });
    return list;
  });
  setTab(key: string) {
    this.tab.set(key);
    this.router.navigate([], { queryParams: { tab: key === 'profile' ? null : key, linked: null, linkError: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }
  /** The unit's health forms (Admin → Health forms), and the ones with a blank form to download. */
  healthForms = computed(() => this.lookups.data().healthFormTypes);
  /**
   * Blank form links, once per link: form types that share a download (Part A/B and A/B/C are one PDF) show one link,
   * named by what their titles have in common.
   */
  blankForms = computed(() => {
    const byUrl = new Map<string, string[]>();
    for (const f of this.healthForms()) if (f.url) byUrl.set(f.url, [...(byUrl.get(f.url) ?? []), f.title]);
    return [...byUrl].map(([url, titles]) => ({ url, title: titles.length === 1 ? titles[0] : sharedTitle(titles) }));
  });
  /** A date, and the form when the unit has any. */
  healthReady = () => !!this.h.completedOn && (!this.healthForms().length || !!this.h.typeId);
  /** Social sign-in providers this site has turned on. */
  providers = signal<string[]>([]);
  private units = inject(UnitService);
  u = signal<any>(null);
  photo = signal<string | null>(null);
  err = signal(''); msg = signal('');
  p: any = {}; a: any = {}; sw: any = {}; h: any = { typeId: null, completedOn: '', file: undefined };
  aw: any = { awardId: null, dateEarned: '', notes: '' }; UT = UserType; rel: any = { relatedUserId: null, type: 2 };
  /** The username and email card; a new emergency contact who isn't a member. */
  acct = { userName: '', email: '' };
  ec = { displayName: '', email: '', phone: '' };
  roleIds: number[] = []; positionIds: number[] = [];
  types = userTypeLabels; typeOpts = userTypeOptions; rels = entries(relationshipLabels);
  genders = genderOptions; needsGender = needsGender;
  names = (l: any[]) => l.map(x => x.title).join(', ');
  isUm = () => this.auth.has(this.auth.roles.UserManager);
  isSm = () => this.auth.has(this.auth.roles.SystemManager);
  appliesTo = (r: { userTypes: number }, userType: number) => (r.userTypes & userType) !== 0;
  /** Roles for this member's type, plus any they already hold. */
  roleOptions = () => this.lookups.data().roles.filter(r => this.appliesTo(r, this.u()?.userType) || this.u()?.roles.some((x: any) => x.roleId === r.id));
  canChangeRole = (r: { title: string }) => r.title === Roles.SystemManager ? this.isSm() : this.isUm();
  /** Positions grouped by member type, this member's type first. */
  positionGroups = (userType: number) => groupPositions(this.lookups.data().positions, userType);
  rankOptions = computed(() => iconOptions(this.lookups.data().ranks));
  unitOptions = computed(() => iconOptions(this.lookups.data().units));
  awardOptions = computed(() => iconOptions(this.lookups.data().awards));
  /** A guardian (not a User Manager) looking at their scout's page. */
  guardianView = () => !this.isSelf() && this.u()?.canEdit && !this.isUm();
  /** The member's guardians and emergency contacts, for the primary contact choice. */
  contactChoices = (u: any) => [
    ...u.guardians.map((g: any) => ({ userId: g.userId, name: g.name, kind: 'guardian' })),
    ...u.emergencyContacts.filter((c: any) => !u.guardians.some((g: any) => g.userId === c.userId))
      .map((c: any) => ({ userId: c.userId, name: c.name, kind: 'emergency contact' })),
  ];
  setPrimary(userId: number | null) {
    this.run(() => this.api.put(`/api/users/${this.u().id}/primary-contact`, { userId }), userId ? 'Primary emergency contact saved.' : 'Primary emergency contact cleared.');
  }
  isSelf = () => this.u()?.id === this.auth.me()?.id;
  /** System Managers (not already emulating) can emulate active members who aren't System Managers. */
  canEmulate = () => {
    const u = this.u();
    return !!u && !this.isSelf() && u.isActive && this.auth.has(this.auth.roles.SystemManager) && !this.auth.me()?.emulatedBy
      && !u.roles.some((r: any) => r.title === this.auth.roles.SystemManager);
  };
  async emulate() {
    if (!confirm(`Sign in as ${this.u().displayName}? You'll see and do exactly what they can, and it's recorded in the audit log.`)) return;
    this.err.set('');
    try { await this.auth.emulate(this.u().id); } catch (e) { this.err.set(errorText(e)); }
  }
  userId = () => this.id() ?? String(this.auth.me()?.id);

  async ngOnInit() {
    if (!this.auth.me()) await this.auth.load();
    this.api.get<{ external: string[] }>('/api/auth/providers').then(p => this.providers.set(p.external ?? [])).catch(() => {});
    const errors: Record<string, string> = {
      taken: 'That account is already linked to another member here.', already: 'A different account of that kind is already linked. Unlink it first.',
      expired: 'The link request expired. Try again.', account: "Your account couldn't be found.", failed: "That account couldn't be linked.",
    };
    if (this.tabParam()) this.tab.set(this.tabParam()!);
    if (this.linked() || this.linkError()) this.tab.set('security');
    if (this.linked()) this.msg.set(`${this.linked()} is linked. You can now sign in with it.`);
    if (this.linkError()) this.err.set(errors[this.linkError()!] ?? "That account couldn't be linked.");
    this.lookups.load();
    if (this.auth.approved()) this.lookups.loadDirectory();
    await this.load();
  }

  private router = inject(Router);

  async load() {
    try {
      const u = await this.api.get(`/api/users/${this.userId()}`).catch(e => {
        if (e instanceof HttpErrorResponse && e.status === 403 && this.id()) { this.router.navigate(['/people', this.id()], { replaceUrl: true }); return null; }
        throw e;
      });
      if (!u) return;
      this.u.set(u);
      this.p = { displayName: u.displayName, phone: u.phone, address: u.address, timeZone: u.timeZone, dateOfBirth: u.dateOfBirth, gender: u.gender ?? '', unitId: u.unitId, allergies: u.allergies ?? '', scoutAccountId: u.scoutAccountId ?? '' };
      this.a = { userType: u.userType, email: u.email, rankId: u.rankId, isActive: u.isActive };
      this.acct = { userName: u.userName ?? '', email: u.email ?? '' };
      this.allergies = u.allergies ?? '';
      this.sw = { swimClassificationId: u.swimClassificationId ?? null, swimClassificationDate: u.swimClassificationDate ?? '' };
      this.yptExpiresOn = u.ypt?.expiresOn ?? '';
      this.h = { ...this.h, completedOn: u.healthDocumentDate ?? '', typeId: u.healthFormTypeId ?? this.h.typeId };
      // A tab this viewer doesn't have (an old link, or someone else's page) falls back to the profile.
      if (!this.tabs().some(t => t.key === this.tab())) this.tab.set('profile');
      this.roleIds = u.roles.map((r: any) => r.roleId);
      this.positionIds = u.positions.map((p: any) => p.positionId);
      const old = this.photo();
      if (old) { URL.revokeObjectURL(old); this.photo.set(null); }
      if (u.photoDocumentId) this.api.imageUrl(u.photoDocumentId).then(x => this.photo.set(x)).catch(() => {});
    } catch (e) { this.err.set(errorText(e)); }
  }

  toggle(list: number[], id: number) { const i = list.indexOf(id); i >= 0 ? list.splice(i, 1) : list.push(id); }

  async run(f: () => Promise<any>, ok: string) {
    this.err.set(''); this.msg.set('');
    try { await f(); this.msg.set(ok); await this.load(); if (this.isSelf()) this.auth.load(); } catch (e) { this.err.set(errorText(e)); }
  }
  saveProfile() {
    // Allergies are saved on their own (Health & safety tab); the profile keeps what's saved.
    this.run(() => this.api.put(`/api/users/${this.u().id}/profile`, { ...this.p, allergies: this.u().allergies ?? null, dateOfBirth: this.p.dateOfBirth || null }), 'Profile saved.');
  }
  /** The allergies box (Health & safety tab). */
  allergies = '';
  saveAllergies() { this.run(() => this.api.put(`/api/users/${this.u().id}/allergies`, { allergies: this.allergies }), 'Allergies saved.'); }
  saveAdmin() { this.run(() => this.api.put(`/api/users/${this.u().id}/admin`, this.a), 'Saved.'); }
  saveSwim() {
    this.run(() => this.api.put(`/api/users/${this.u().id}/swim`, { swimClassificationId: this.sw.swimClassificationId,
      swimClassificationDate: this.sw.swimClassificationId ? this.sw.swimClassificationDate || null : null }), 'Swim classification saved.');
  }
  /** Youth Protection Training expiration (Youth Protection Officers edit it). */
  yptExpiresOn = '';
  yptLabel(status: string) { return ({ current: 'Current', expiring: 'Expiring soon', expired: 'Expired', unknown: 'Not recorded' } as any)[status] ?? status; }
  saveYpt() {
    this.run(() => this.api.put(`/api/users/${this.u().id}/ypt`, { expiresOn: this.yptExpiresOn || null }), 'Youth Protection Training saved.');
  }
  saveRoles() { this.run(() => this.api.put(`/api/users/${this.u().id}/roles`, this.roleIds), 'Roles saved.'); }
  addAward() {
    this.run(async () => {
      await this.api.post(`/api/users/${this.u().id}/awards`, { awardId: this.aw.awardId, dateEarned: this.aw.dateEarned || null, notes: this.aw.notes || null });
      this.aw = { awardId: null, dateEarned: '', notes: '' };
    }, 'Award added.');
  }
  removeAward(w: any) {
    if (confirm(`Remove ${w.title} from ${this.u().displayName}?`)) this.run(() => this.api.delete(`/api/users/${this.u().id}/awards/${w.id}`), 'Award removed.');
  }
  savePositions() { this.run(() => this.api.put(`/api/users/${this.u().id}/positions`, this.positionIds), 'Positions saved.'); }
  async addRel() {
    this.err.set(''); this.msg.set('');
    try {
      const r = await this.api.post(`/api/users/${this.u().id}/relationships`, this.rel);
      this.msg.set(r.pending ? 'Request sent. They need to confirm it before it counts.' : 'Added.');
      this.rel = { relatedUserId: null, type: 2 };
      await this.load();
    } catch (e) { this.err.set(errorText(e)); }
  }
  saveAccount() {
    const emailChanged = this.acct.email.trim() !== (this.u().email ?? '');
    this.run(() => this.api.put(`/api/users/${this.u().id}/account`, { userName: this.acct.userName.trim(), email: this.acct.email.trim() }),
      emailChanged && this.acct.email.trim() ? `Saved. We sent a link to ${this.acct.email.trim()}: notifications go there once it's opened.` : 'Saved.');
  }
  /** User Manager: confirms the member's email without the link (e.g. checked with them in person). */
  markEmailConfirmed() {
    const u = this.u();
    if (!confirm(`Mark ${u.email} as confirmed for ${u.displayName}? Only do this when you know it's their address: notifications start going to it.`)) return;
    this.run(() => this.api.post(`/api/users/${u.id}/email/confirm`), `${u.email} is confirmed.`);
  }
  async resendConfirmation() {
    this.err.set(''); this.msg.set('');
    try { const r = await this.api.post<{ sentTo: string }>('/api/auth/confirm-email/send'); this.msg.set(`A new link is on its way to ${r.sentTo}.`); }
    catch (e) { this.err.set(errorText(e)); }
  }
  async addContact() {
    this.err.set(''); this.msg.set('');
    try {
      const r = await this.api.post(`/api/users/${this.u().id}/emergency-contacts`,
        { displayName: this.ec.displayName.trim(), email: this.ec.email.trim() || null, phone: this.ec.phone.trim() || null });
      this.msg.set(r.pending ? `${this.ec.displayName.trim()} is already a member here: they've been asked to confirm.`
        : r.invited ? `Added. ${this.ec.displayName.trim()} was emailed an invitation to claim an account (they don't have to).` : 'Added.');
      this.ec = { displayName: '', email: '', phone: '' };
      await this.load();
    } catch (e) { this.err.set(errorText(e)); }
  }
  stopBeingContact(x: any) {
    if (!confirm(`Stop being ${x.name}'s emergency contact?`)) return;
    this.run(() => this.api.delete(`/api/users/${x.userId}/relationships/${x.id}`), `You're no longer ${x.name}'s emergency contact.`);
  }
  answer(id: number, accept: boolean) {
    this.run(() => this.api.post(`/api/users/relationship-requests/${id}/${accept ? 'confirm' : 'decline'}`), accept ? 'Confirmed.' : 'Declined.');
  }
  removeRel(id: number) { this.run(() => this.api.delete(`/api/users/${this.u().id}/relationships/${id}`), 'Removed.'); }
  uploadPhoto(f?: File) { if (f) this.run(() => this.api.upload(`/api/users/${this.u().id}/photo`, f), 'Photo updated.'); }
  removePhoto() {
    if (!confirm(this.isSelf() ? 'Remove your photo?' : `Remove ${this.u().displayName}'s photo?`)) return;
    this.run(() => this.api.delete(`/api/users/${this.u().id}/photo`), 'Photo removed.');
  }
  /** Providers to show: the ones turned on, plus any linked earlier (so they can be unlinked). */
  signInProviders = () => [...new Set([...this.providers(), ...(this.auth.me()?.logins ?? [])])];
  isLinked = (provider: string) => (this.auth.me()?.logins ?? []).includes(provider);
  reauth = inject(ReauthTicket);
  /** The provider being linked, while confirming it's you. */
  linkingTo = signal<string | null>(sessionStorage.getItem(LINK_PENDING_KEY));
  /** A social confirmation leaves the page: carry on linking when it comes back. */
  rememberLink() { const p = this.linkingTo(); if (p) sessionStorage.setItem(LINK_PENDING_KEY, p); }
  /**
   * Links a social login: you confirm it's you first (the server asks for it), then the provider's sign-in opens and
   * comes back to this page.
   */
  async link(provider: string) {
    this.err.set('');
    sessionStorage.removeItem(LINK_PENDING_KEY);
    if (!this.reauth.confirmed()) { this.reauth.notice.set(''); this.linkingTo.set(provider); return; }
    try {
      const { ticket } = await this.api.post<{ ticket: string }>('/api/auth/link-ticket', {}, this.reauth.headers());
      this.reauth.ticket.set(null);
      const url = this.units.externalLoginUrl(provider);
      location.assign(`${url}${url.includes('?') ? '&' : '?'}link=${encodeURIComponent(ticket)}`);
    } catch (e) {
      this.err.set(errorText(e));
      if ((e as any)?.error?.reauthRequired) { this.reauth.ticket.set(null); this.linkingTo.set(provider); }
    }
  }
  unlink(provider: string) {
    if (!confirm(`Unlink ${provider}? You won't be able to sign in with it until it's linked again.`)) return;
    this.run(() => this.api.delete(`/api/auth/logins/${provider}`), `${provider} unlinked.`);
  }
  logoutEverywhere() {
    if (!confirm('Sign out on every device, including this one?')) return;
    this.auth.logoutEverywhere().catch(e => this.err.set(errorText(e)));
  }
  unlock() { this.run(() => this.api.post(`/api/users/${this.u().id}/unlock`), `${this.u().displayName}'s account is unlocked.`); }
  resetMfa() {
    if (!confirm(`Turn off two-step verification for ${this.u().displayName}? Only do this when you're sure it's them asking.`)) return;
    this.run(() => this.api.post(`/api/users/${this.u().id}/mfa/reset`), 'Two-step verification is off for this member.');
  }
  removeHealth() { this.run(() => this.api.delete(`/api/users/${this.u().id}/health-document`), 'Health form removed.'); }
  /** The form type and date completed, without uploading a file (e.g. a renewed form already on file). */
  saveHealthDate() {
    this.run(() => this.api.put(`/api/users/${this.u().id}/health-date`, { completedOn: this.h.completedOn, typeId: this.h.typeId }),
      'Form type and date completed saved.');
  }
  /** Ticked in the health form dialog: the uploader authorizes storing the form electronically. */
  healthAuthorized = false;
  uploadHealth() {
    if (!this.healthAuthorized) return;
    this.run(() => this.api.upload(`/api/users/${this.u().id}/health-document`, this.h.file,
      { completedOn: this.h.completedOn, ...(this.h.typeId ? { typeId: this.h.typeId } : {}), storageAuthorized: 'true' }), 'Health form uploaded.');
  }
  /** The insurance card file chosen, and the storage authorization ticked in its dialog. */
  insFile?: File;
  insAuthorized = false;
  uploadInsurance() {
    if (!this.insAuthorized || !this.insFile) return;
    const f = this.insFile;
    this.insFile = undefined;
    this.run(() => this.api.upload(`/api/users/${this.u().id}/insurance-card`, f, { storageAuthorized: 'true' }), 'Insurance card uploaded.');
  }
  removeInsurance() {
    if (!confirm(`Remove the insurance card stored for ${this.u().displayName}? It can't be undone.`)) return;
    this.run(() => this.api.delete(`/api/users/${this.u().id}/insurance-card`), 'Insurance card removed.');
  }
  setActive(active: boolean) {
    const name = this.u().displayName;
    if (!active && !confirm(`Deactivate ${name}? They're signed out, can't sign in, and leave lists and channels until reactivated. Their records are kept.`)) return;
    this.run(() => this.api.put(`/api/users/${this.u().id}/active`, { isActive: active }), active ? `${name} is active again.` : `${name} is deactivated.`);
  }
  deleteUser() { if (confirm('Remove this member? Their account is deactivated and hidden; records are kept.')) this.run(() => this.api.delete(`/api/users/${this.u().id}`), 'Member removed.'); }
}

/** What several titles start with ("Annual Health and Medical Record (680-001)"), else the first title. */
function sharedTitle(titles: string[]): string {
  let prefix = titles[0];
  for (const t of titles) while (!t.startsWith(prefix)) prefix = prefix.slice(0, -1);
  prefix = prefix.replace(/[\s,/:;–-]+$/, '').replace(/\s+\S*$/, m => /[)\]]$/.test(m) ? m : '');
  return prefix.trim().length >= 5 ? prefix.trim() : titles[0];
}
