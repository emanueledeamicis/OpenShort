import { Component, OnInit, OnDestroy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ReactiveFormsModule, AbstractControl, FormBuilder, FormGroup, ValidationErrors, Validators } from '@angular/forms';
import { TableModule } from 'primeng/table';
import { ButtonModule } from 'primeng/button';
import { DialogModule } from 'primeng/dialog';
import { InputTextModule } from 'primeng/inputtext';
import { MessageModule } from 'primeng/message';
import { TooltipModule } from 'primeng/tooltip';
import { Subscription } from 'rxjs';
import { DomainService } from '../../../core/services/domain.service';
import { Domain, DomainNotFoundBehavior, UpdateDomainDto } from '../../../core/models/api.models';
import { HostError, hostErrorMessages, isUnfinishedHost, readHost } from '../domain-host';

@Component({
    selector: 'app-domains-list',
    standalone: true,
    imports: [
        CommonModule,
        ReactiveFormsModule,
        TableModule,
        ButtonModule,
        DialogModule,
        InputTextModule,
        MessageModule,
        TooltipModule
    ],
    templateUrl: './domains-list.html',
    styleUrl: './domains-list.css'
})
export class DomainsListComponent implements OnInit, OnDestroy {
    private static readonly loadDomainsErrorMessage = 'Unable to load domains.';
    private static readonly createDomainErrorMessage = 'Failed to create domain. Please try again.';
    private static readonly updateDomainErrorMessage = 'Failed to update domain settings. Please try again.';
    private static readonly loadLinkCountErrorMessage = 'Unable to load the number of links for this domain.';
    private static readonly deleteDomainErrorMessage = 'Failed to delete domain. Please try again.';

    domains: Domain[] = [];
    loading = false;
    showDialog = false;
    showSettingsDialog = false;
    showDeleteConfirm = false;
    showFinalConfirm = false;
    showDeactivateConfirm = false;
    saving = false;
    savingSettings = false;
    deleting = false;
    pageErrorMessage = '';
    errorMessage = '';
    settingsErrorMessage = '';
    domainForm: FormGroup;
    settingsForm: FormGroup;
    selectedDomain: Domain | null = null;
    // While the host is being typed, what is only unfinished is not reported as an error
    hostFocused = false;
    linkCount = 0;
    // Links of the domain being turned off; null when the number could not be loaded
    deactivateLinkCount: number | null = null;
    readonly domainNotFoundBehavior = DomainNotFoundBehavior;
    private subscription = new Subscription();
    private linkCountRequest?: Subscription;

    constructor(
        private domainService: DomainService,
        private fb: FormBuilder,
        private cdr: ChangeDetectorRef
    ) {
        this.domainForm = this.fb.group({
            host: ['', DomainsListComponent.hostValidator]
        });

        // The answer of the server is about the host that was sent, not the one being typed now
        this.subscription.add(this.domainForm.valueChanges.subscribe(() => {
            this.errorMessage = '';
        }));

        this.settingsForm = this.fb.group({
            isActive: [true],
            notFoundBehavior: [DomainNotFoundBehavior.OpenShortPage, Validators.required],
            notFoundRedirectUrl: ['']
        });
    }

    ngOnInit() {
        this.loadDomains();
    }

    ngOnDestroy() {
        this.subscription.unsubscribe();
    }

    loadDomains() {
        this.loading = true;
        this.pageErrorMessage = '';
        this.cdr.detectChanges();

        const sub = this.domainService.getAll().subscribe({
            next: (data) => {
                this.domains = data;
                this.loading = false;
                this.cdr.detectChanges();
            },
            error: (err) => {
                this.pageErrorMessage = this.extractApiErrorMessage(err, DomainsListComponent.loadDomainsErrorMessage);
                this.loading = false;
                this.cdr.detectChanges();
            }
        });

        this.subscription.add(sub);
    }

    openCreateDialog() {
        this.domainForm.reset();
        this.errorMessage = '';
        this.pageErrorMessage = '';
        this.showDialog = true;
    }

    closeDialog() {
        this.showDialog = false;
        this.errorMessage = '';
    }

    openSettingsDialog(domain: Domain) {
        // The dialog may have been closed with a count still loading: its answer is for the previous opening
        this.cancelLinkCountRequest();
        this.selectedDomain = domain;
        this.settingsErrorMessage = '';
        this.settingsForm.reset({
            isActive: domain.isActive,
            notFoundBehavior: domain.notFoundBehavior ?? DomainNotFoundBehavior.OpenShortPage,
            notFoundRedirectUrl: domain.notFoundRedirectUrl ?? ''
        });
        this.showSettingsDialog = true;
    }

    closeSettingsDialog() {
        this.showSettingsDialog = false;
        this.showDeactivateConfirm = false;
        this.settingsErrorMessage = '';
        this.selectedDomain = null;
    }

    saveDomainSettings() {
        // A second click while a request is running must not send it again
        if (!this.selectedDomain || this.savingSettings) {
            return;
        }

        const dto = this.buildUpdateDomainDto();
        if (!dto) {
            return;
        }

        // Turning a domain off stops all its links at once: ask first
        if (this.selectedDomain.isActive && !dto.isActive) {
            this.askDeactivateConfirm(this.selectedDomain.id);
            return;
        }

        this.sendDomainSettings(this.selectedDomain.id, dto);
    }

    closeDeactivateConfirm() {
        this.showDeactivateConfirm = false;
    }

    confirmDeactivate() {
        // A second click while the request is running must not send it again
        if (!this.selectedDomain || this.savingSettings) return;

        const dto = this.buildUpdateDomainDto();
        if (!dto) {
            this.showDeactivateConfirm = false;
            return;
        }

        this.sendDomainSettings(this.selectedDomain.id, dto);
    }

    private cancelLinkCountRequest() {
        if (this.linkCountRequest && !this.linkCountRequest.closed) {
            this.linkCountRequest.unsubscribe();
            this.savingSettings = false;
        }

        this.linkCountRequest = undefined;
        this.settingsForm.enable();
    }

    private askDeactivateConfirm(domainId: number) {
        this.savingSettings = true;
        this.settingsErrorMessage = '';
        // The confirmation must describe what will be saved: no change while the count is loading
        this.settingsForm.disable();
        this.cdr.detectChanges();

        const openConfirm = (count: number | null) => {
            this.savingSettings = false;
            this.settingsForm.enable();
            // The settings dialog may have been closed while the count was loading
            if (!this.showSettingsDialog || this.selectedDomain?.id !== domainId) {
                this.cdr.detectChanges();
                return;
            }

            if (count === 0) {
                // No link stops redirecting: nothing to confirm
                const dto = this.buildUpdateDomainDto();
                if (dto) {
                    this.sendDomainSettings(domainId, dto);
                }
                return;
            }

            this.deactivateLinkCount = count;
            this.showDeactivateConfirm = true;
            this.cdr.detectChanges();
        };

        this.linkCountRequest = this.domainService.getLinkCount(domainId).subscribe({
            next: (count) => openConfirm(count),
            error: () => openConfirm(null)
        });

        this.subscription.add(this.linkCountRequest);
    }

    private sendDomainSettings(domainId: number, dto: UpdateDomainDto) {
        this.savingSettings = true;
        this.settingsErrorMessage = '';
        this.cdr.detectChanges();

        const sub = this.domainService.update(domainId, dto).subscribe({
            next: () => {
                this.savingSettings = false;
                this.closeSettingsDialog();
                this.loadDomains();
            },
            error: (err) => {
                this.savingSettings = false;
                this.showDeactivateConfirm = false;
                this.settingsErrorMessage = this.extractApiErrorMessage(err, DomainsListComponent.updateDomainErrorMessage);
                this.cdr.detectChanges();
            }
        });

        this.subscription.add(sub);
    }

    private static hostValidator(control: AbstractControl): ValidationErrors | null {
        const result = readHost(control.value || '');
        return 'error' in result ? { [result.error]: true } : null;
    }

    // The error under the field. A missing host is not an error until the field has been left
    get hostError(): string | null {
        const control = this.domainForm.get('host');
        const error = Object.keys(control?.errors ?? {})[0] as HostError | undefined;
        if (!error || (error === 'required' && !control?.touched)) {
            return null;
        }

        if (this.hostFocused && isUnfinishedHost(control?.value || '')) {
            return null;
        }

        return hostErrorMessages[error];
    }

    // Shown under the field when the host that will be stored is not what was typed. The spaces
    // around it and the dot that ends it are dropped without a word
    get hostToStore(): string | null {
        const value: string = this.domainForm.get('host')?.value || '';
        const result = readHost(value);
        if ('error' in result) {
            return null;
        }

        return result.host !== value.trim().replace(/\.$/, '') ? result.host : null;
    }

    saveDomain() {
        if (this.domainForm.invalid) {
            this.domainForm.markAllAsTouched();
            return;
        }

        this.saving = true;
        this.errorMessage = '';
        this.cdr.detectChanges();

        const result = readHost(this.domainForm.value.host || '');
        const dto = { host: 'error' in result ? '' : result.host };

        const sub = this.domainService.create(dto).subscribe({
            next: () => {
                this.saving = false;
                this.closeDialog();
                this.loadDomains();
            },
            error: (err) => {
                this.saving = false;
                this.errorMessage = this.extractApiErrorMessage(err, DomainsListComponent.createDomainErrorMessage);
                this.cdr.detectChanges();
            }
        });
        this.subscription.add(sub);
    }

    // Delete - First Confirmation
    openDeleteConfirm(domain: Domain) {
        this.selectedDomain = domain;
        this.linkCount = 0;
        this.showDeleteConfirm = true;

        // Load link count
        const sub = this.domainService.getLinkCount(domain.id).subscribe({
            next: (count) => {
                this.linkCount = count;
                this.cdr.detectChanges();
            },
            error: (err) => {
                this.pageErrorMessage = this.extractApiErrorMessage(err, DomainsListComponent.loadLinkCountErrorMessage);
                this.cdr.detectChanges();
            }
        });
        this.subscription.add(sub);
    }

    closeDeleteConfirm() {
        this.showDeleteConfirm = false;
        this.selectedDomain = null;
        this.linkCount = 0;
    }

    // Delete - Proceed to Final Confirmation
    proceedToFinalConfirm() {
        this.showDeleteConfirm = false;
        this.showFinalConfirm = true;
    }

    closeFinalConfirm() {
        this.showFinalConfirm = false;
        this.selectedDomain = null;
        this.linkCount = 0;
    }

    // Delete - Execute
    confirmDelete() {
        // A second click while the request is running must not send it again
        if (!this.selectedDomain || this.deleting) return;

        this.deleting = true;
        this.cdr.detectChanges();
        const sub = this.domainService.delete(this.selectedDomain.id).subscribe({
            next: () => {
                this.deleting = false;
                this.closeFinalConfirm();
                this.loadDomains();
            },
            error: (err) => {
                this.deleting = false;
                this.pageErrorMessage = this.extractApiErrorMessage(err, DomainsListComponent.deleteDomainErrorMessage);
                this.cdr.detectChanges();
            }
        });
        this.subscription.add(sub);
    }

    requiresCustomUrl(): boolean {
        return this.settingsForm.get('notFoundBehavior')?.value === DomainNotFoundBehavior.RedirectToCustomUrl;
    }

    private buildUpdateDomainDto(): UpdateDomainDto | null {
        const notFoundBehavior = this.settingsForm.get('notFoundBehavior')?.value as DomainNotFoundBehavior;
        const rawRedirectUrl = this.settingsForm.get('notFoundRedirectUrl')?.value as string | null;
        const notFoundRedirectUrl = rawRedirectUrl?.trim() || null;

        if (notFoundBehavior === DomainNotFoundBehavior.RedirectToCustomUrl) {
            const isValidUrl = !!notFoundRedirectUrl && /^https?:\/\/.+/i.test(notFoundRedirectUrl);
            if (!isValidUrl) {
                this.settingsErrorMessage = 'Enter a valid absolute URL for the custom 404 redirect.';
                this.cdr.detectChanges();
                return null;
            }
        }

        return {
            isActive: !!this.settingsForm.get('isActive')?.value,
            notFoundBehavior,
            notFoundRedirectUrl: notFoundBehavior === DomainNotFoundBehavior.RedirectToCustomUrl ? notFoundRedirectUrl : null
        };
    }

    private extractApiErrorMessage(err: any, fallbackMessage: string): string {
        const apiError = err?.error;
        const validationErrors = apiError?.errors;

        if (validationErrors && typeof validationErrors === 'object') {
            const messages = Object.values(validationErrors)
                .flatMap((value) => Array.isArray(value) ? value : [value])
                .filter((value): value is string => typeof value === 'string' && value.trim().length > 0);

            if (messages.length > 0) {
                return messages.join(' ');
            }
        }

        return apiError?.message || apiError?.detail || apiError?.title || fallbackMessage;
    }
}
