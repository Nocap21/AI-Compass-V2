import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { Navbar } from '../navbar/navbar';
import { ComparisonBar } from '../comparison-bar/comparison-bar';
import { OnboardingPrompt } from '../onboarding-prompt/onboarding-prompt';

@Component({
  imports: [Navbar, RouterOutlet, ComparisonBar, OnboardingPrompt],
  selector: 'app-main-layout',
  styleUrl: './main-layout.scss',
  templateUrl: './main-layout.html',
})
export class MainLayout {}
