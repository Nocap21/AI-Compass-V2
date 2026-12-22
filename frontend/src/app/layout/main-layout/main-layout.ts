import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { Navbar } from '../navbar/navbar';
import { ComparisonBar } from '../comparison-bar/comparison-bar';

@Component({
  imports: [Navbar, RouterOutlet, ComparisonBar],
  selector: 'app-main-layout',
  styleUrl: './main-layout.scss',
  templateUrl: './main-layout.html',
})
export class MainLayout {}
